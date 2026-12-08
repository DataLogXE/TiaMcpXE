// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Renders a LAD/FBD network (FlgNet: parts, operands, wires) as operand-centric statements, e.g.
    /// <c>#q := #a AND NOT #b</c>, <c>S #x IF P_TRIG(#cmd)</c>, <c>Move(in: 0, out1 → #y) IF #a</c>,
    /// <c>CALL "FB"["IDB"](p: #v)</c>. Logic parts (contacts, OR/AND boxes, comparators) become expressions of the
    /// statement that consumes them. Jump labels, jumps, and returns are explicit (<c>LABEL x</c>, <c>JMP x IF #c</c>,
    /// <c>RETURN IF false</c>); statements behind a constant FALSE condition get a warning. Operand uses with read/write
    /// classification are recorded for code search. Approximation for reading, not a round-trip format.
    /// </summary>
    internal static class SimaticMlFlgNetRenderer
    {
        private const int MaxExpressionLength = 600;

        private static readonly HashSet<string> CoilParts = new HashSet<string>(StringComparer.Ordinal)
        {
            "Coil", "SCoil", "RCoil", "NCoil", "PCoil", "Ncoil"
        };

        private static readonly Dictionary<string, string> Comparators = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Eq"] = "=", ["Ne"] = "<>", ["Gt"] = ">", ["Ge"] = ">=", ["Lt"] = "<", ["Le"] = "<="
        };

        private static readonly HashSet<string> ExpressionParts = new HashSet<string>(StringComparer.Ordinal)
        {
            "Contact", "PContact", "NContact", "O", "A", "X", "Eq", "Ne", "Gt", "Ge", "Lt", "Le", "InRange", "OutRange", "NOT", "Not"
        };

        /// <summary>Parts whose operand pin is only read (all other parts write their operand, e.g. coils, SR, counters).</summary>
        private static readonly HashSet<string> ReadOperandParts = new HashSet<string>(StringComparer.Ordinal)
        {
            "Contact", "PContact", "NContact"
        };

        /// <summary>Instruction pins that are InOut (read and written); other input pins are read, output pins written.</summary>
        private static readonly Dictionary<string, string[]> ReadWritePins = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Inc"] = new[] { "operand" },
            ["Dec"] = new[] { "operand" },
            ["Serialize"] = new[] { "POS", "DEST_ARRAY" },
            ["Deserialize"] = new[] { "POS" }
        };


        private enum EndKind
        {
            Powerrail,
            Ident,
            Name,
            Open
        }

        private struct End
        {
            public EndKind Kind;
            public string Uid;
            public string Pin;
        }

        private sealed class Net
        {
            public readonly Dictionary<string, XElement> Parts = new Dictionary<string, XElement>(StringComparer.Ordinal);
            public readonly List<string> PartOrder = new List<string>();
            public readonly Dictionary<string, string> Operands = new Dictionary<string, string>(StringComparer.Ordinal);
            public readonly Dictionary<string, End> Inputs = new Dictionary<string, End>(StringComparer.Ordinal);
            public readonly Dictionary<string, List<string>> InputPins = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            public readonly Dictionary<string, List<End>> OutputSinks = new Dictionary<string, List<End>>(StringComparer.Ordinal);
            public readonly Dictionary<string, List<string>> OutputPins = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            public readonly HashSet<string> Visiting = new HashSet<string>(StringComparer.Ordinal);
            public readonly Dictionary<string, XElement> Accesses = new Dictionary<string, XElement>(StringComparer.Ordinal);

            /// <summary>Operand (IdentCon) wired to a part pin: Ident → part input, or part output → Ident.</summary>
            public readonly List<KeyValuePair<string, End>> IdentInputs = new List<KeyValuePair<string, End>>();
            public readonly List<KeyValuePair<string, End>> IdentOutputs = new List<KeyValuePair<string, End>>();

            /// <summary>Statement index that rendered a part (first one wins for shared logic).</summary>
            public readonly Dictionary<string, int> PartStatement = new Dictionary<string, int>(StringComparer.Ordinal);
            public int CurrentStatement;
        }

        public static void Render(XElement flgNet, SimaticMlNetwork network)
        {
            var net = new Net();
            foreach (var label in SimaticMlDocumentReader.Children(SimaticMlDocumentReader.Child(flgNet, "Labels"), "LabelDeclaration"))
            {
                // Jump targets; without them a JMP in another network has no visible destination.
                network.Statements.Add("LABEL " + SimaticMlDocumentReader.Child(label, "Label")?.Attribute("Name")?.Value);
            }

            foreach (var element in SimaticMlDocumentReader.Children(SimaticMlDocumentReader.Child(flgNet, "Parts")))
            {
                var uid = element.Attribute("UId")?.Value;
                if (uid == null)
                {
                    continue;
                }

                if (element.Name.LocalName == "Access")
                {
                    net.Operands[uid] = SimaticMlOperands.RenderAccess(element);
                    net.Accesses[uid] = element;
                    var scope = element.Attribute("Scope")?.Value;
                    var text = net.Operands[uid];
                    if ((scope == "LiteralConstant" || scope == "TypedConstant") && SimaticMlOperands.IsStringLiteral(text))
                    {
                        network.StringConstants.Add(new SimaticMlCodeText { Line = 0, Text = text });
                    }
                }
                else
                {
                    net.Parts[uid] = element;
                    net.PartOrder.Add(uid);
                }
            }

            foreach (var wire in SimaticMlDocumentReader.Children(SimaticMlDocumentReader.Child(flgNet, "Wires"), "Wire"))
            {
                var ends = wire.Elements().Select(ToEnd).ToList();
                if (ends.Count < 2)
                {
                    continue;
                }

                var source = ends[0];
                foreach (var sink in ends.Skip(1))
                {
                    if (sink.Kind == EndKind.Name)
                    {
                        net.Inputs[Key(sink.Uid, sink.Pin)] = source;
                        AddPin(net.InputPins, sink.Uid, sink.Pin);
                        if (source.Kind == EndKind.Ident)
                        {
                            net.IdentInputs.Add(new KeyValuePair<string, End>(source.Uid, sink));
                        }
                    }
                    else if (sink.Kind == EndKind.Ident && source.Kind == EndKind.Name)
                    {
                        net.IdentOutputs.Add(new KeyValuePair<string, End>(sink.Uid, source));
                    }

                    if (source.Kind == EndKind.Name)
                    {
                        var key = Key(source.Uid, source.Pin);
                        if (!net.OutputSinks.TryGetValue(key, out var list))
                        {
                            net.OutputSinks[key] = list = new List<End>();
                        }

                        list.Add(sink);
                        AddPin(net.OutputPins, source.Uid, source.Pin);
                    }
                }
            }

            foreach (var uid in net.PartOrder)
            {
                try
                {
                    net.CurrentStatement = network.Statements.Count;
                    var statement = Statement(net, uid);
                    if (!string.IsNullOrEmpty(statement))
                    {
                        network.Statements.Add(statement);
                        if (statement.EndsWith(" IF false", StringComparison.OrdinalIgnoreCase))
                        {
                            network.Warnings.Add("Statement " + network.Statements.Count + " never executes: its condition is the constant FALSE.");
                        }
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is KeyNotFoundException)
                {
                    network.Warnings.Add("Part " + uid + " not rendered: " + ex.Message);
                }
            }

            CollectUses(net, network);
        }

        /// <summary>Operand uses with read/write classification from the wiring (see <see cref="SimaticMlOperandUse"/>).</summary>
        private static void CollectUses(Net net, SimaticMlNetwork network)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);

            void Add(string operand, string access, int? statement)
            {
                if (!string.IsNullOrEmpty(operand) && seen.Add(operand + "|" + access + "|" + statement))
                {
                    network.Uses.Add(new SimaticMlOperandUse { Operand = operand, Access = access, Statement = statement });
                }
            }

            void AddOperand(string accessUid, string access, string partUid)
            {
                if (!net.Accesses.TryGetValue(accessUid, out var element) || !SimaticMlOperands.IsOperandScope(element.Attribute("Scope")?.Value))
                {
                    return;
                }

                var statement = StatementOf(net, partUid);
                Add(net.Operands[accessUid], access, statement);
                foreach (var index in IndexAccesses(element))
                {
                    Add(SimaticMlOperands.RenderAccess(index), SimaticMlOperandUse.Read, statement);
                }
            }

            foreach (var pair in net.IdentInputs)
            {
                AddOperand(pair.Key, InputAccess(net, pair.Value.Uid, pair.Value.Pin), pair.Value.Uid);
            }

            foreach (var pair in net.IdentOutputs)
            {
                AddOperand(pair.Key, SimaticMlOperandUse.Write, pair.Value.Uid);
            }

            foreach (var uid in net.PartOrder)
            {
                var part = net.Parts[uid];
                var statement = StatementOf(net, uid);
                var info = part.Name.LocalName == "Call" ? SimaticMlDocumentReader.Child(part, "CallInfo") : null;
                var callee = info?.Attribute("Name")?.Value;
                if (!string.IsNullOrEmpty(callee))
                {
                    Add("\"" + callee + "\"", SimaticMlOperandUse.Call, statement);
                }

                var instance = SimaticMlDocumentReader.Child(info ?? part, "Instance");
                if (instance != null)
                {
                    Add(SimaticMlOperands.RenderAccess(instance), SimaticMlOperandUse.Call, statement);
                }

                var call = SimaticMlCall.FromCallInfo(info);
                if (call != null)
                {
                    call.Statement = statement;
                    network.Calls.Add(call);
                }
            }
        }

        private static int? StatementOf(Net net, string partUid)
        {
            return partUid != null && net.PartStatement.TryGetValue(partUid, out var index) ? index : (int?)null;
        }

        private static string InputAccess(Net net, string partUid, string pin)
        {
            if (!net.Parts.TryGetValue(partUid, out var part))
            {
                return SimaticMlOperandUse.Read;
            }

            if (part.Name.LocalName == "Call")
            {
                var section = SimaticMlDocumentReader.Children(SimaticMlDocumentReader.Child(part, "CallInfo"), "Parameter")
                    .FirstOrDefault(p => p.Attribute("Name")?.Value == pin)?.Attribute("Section")?.Value;
                return section == "InOut" ? SimaticMlOperandUse.ReadWrite : section == "Output" ? SimaticMlOperandUse.Write : SimaticMlOperandUse.Read;
            }

            var name = PartName(part);
            if (ReadWritePins.TryGetValue(name, out var pins) && pins.Contains(pin))
            {
                return SimaticMlOperandUse.ReadWrite;
            }

            if (pin == "bit" || (pin == "operand" && !ReadOperandParts.Contains(name)))
            {
                // Edge memory bits and coil / flip-flop / counter operands are written.
                return SimaticMlOperandUse.Write;
            }

            return SimaticMlOperandUse.Read;
        }

        /// <summary>Variables used as array indexes inside an operand, e.g. #i in #values[#i].</summary>
        private static IEnumerable<XElement> IndexAccesses(XElement access)
        {
            return access.Descendants()
                .Where(e => e.Name.LocalName == "Access" && SimaticMlOperands.IsOperandScope(e.Attribute("Scope")?.Value));
        }

        private static void Mark(Net net, string uid)
        {
            if (!net.PartStatement.ContainsKey(uid))
            {
                net.PartStatement[uid] = net.CurrentStatement;
            }
        }

        private static string Statement(Net net, string uid)
        {
            var part = net.Parts[uid];
            var name = PartName(part);
            if (ExpressionParts.Contains(name) && net.OutputPins.ContainsKey(uid))
            {
                // Rendered inside the consuming statement.
                return null;
            }

            Mark(net, uid);
            switch (name)
            {
                case "Jump":
                    return "JMP " + (Input(net, uid, "label") ?? "?") + If(Input(net, uid, "in"));
                case "JumpN":
                    return "JMP " + (Input(net, uid, "label") ?? "?") + " IF NOT " + Group(Input(net, uid, "in") ?? "TRUE");
                case "Return":
                    return "RETURN" + If(Input(net, uid, "in"));
            }

            if (CoilParts.Contains(name))
            {
                var condition = Input(net, uid, "in");
                var operand = Input(net, uid, "operand") ?? "?";
                switch (name)
                {
                    case "SCoil":
                        return "S " + operand + If(condition);
                    case "RCoil":
                        return "R " + operand + If(condition);
                    case "NCoil":
                    case "Ncoil":
                        return operand + " := NOT " + Group(condition ?? "TRUE");
                    default:
                        return operand + " := " + (IsNegated(part, "operand") ? "NOT " + Group(condition ?? "TRUE") : condition ?? "TRUE");
                }
            }

            if (ExpressionParts.Contains(name))
            {
                // A dangling logic result is shown on its own.
                return Output(net, uid, "out");
            }

            var header = part.Name.LocalName == "Call" ? CallHeader(part) : name + InstanceSuffix(part);
            var arguments = new List<string>();
            if (net.InputPins.TryGetValue(uid, out var inputs))
            {
                arguments.AddRange(inputs.Where(p => p != "en").Select(p => p + ": " + (Input(net, uid, p) ?? "?")));
            }

            if (net.OutputPins.TryGetValue(uid, out var outputs))
            {
                foreach (var pin in outputs.Where(p => p != "eno"))
                {
                    var targets = net.OutputSinks[Key(uid, pin)]
                        .Where(e => e.Kind == EndKind.Ident)
                        .Select(e => Operand(net, e.Uid))
                        .ToList();
                    if (targets.Count > 0)
                    {
                        arguments.Add(pin + " → " + string.Join(", ", targets));
                    }
                }
            }

            return header + "(" + string.Join(", ", arguments) + ")" + If(Input(net, uid, "en"));
        }

        private static string Output(Net net, string uid, string pin)
        {
            var visitKey = Key(uid, pin);
            if (!net.Visiting.Add(visitKey))
            {
                return "P" + uid + "." + pin;
            }

            try
            {
                Mark(net, uid);
                var part = net.Parts[uid];
                var name = PartName(part);
                string result;
                switch (name)
                {
                    case "Contact":
                        var contact = Negate(part, "operand", Input(net, uid, "operand"));
                        var power = Input(net, uid, "in");
                        result = IsTrue(contact) ? power ?? "TRUE" : And(power, contact);
                        break;
                    case "PContact":
                    case "NContact":
                        result = And(
                            Input(net, uid, "pre") ?? Input(net, uid, "in"),
                            (name == "PContact" ? "P_TRIG(" : "N_TRIG(") + Input(net, uid, "operand") + ")");
                        break;
                    case "O":
                    case "A":
                    case "X":
                        var op = name == "O" ? " OR " : name == "A" ? " AND " : " XOR ";
                        var terms = InputTerms(net, uid, part);
                        result = terms.Count == 1 ? terms[0] : "(" + string.Join(op, terms) + ")";
                        break;
                    case "NOT":
                    case "Not":
                        result = "NOT " + Group(Input(net, uid, "in") ?? "?");
                        break;
                    case "InRange":
                    case "OutRange":
                        var range = Input(net, uid, "min") + " <= " + Input(net, uid, "in") + " <= " + Input(net, uid, "max");
                        result = And(Input(net, uid, "pre"), name == "InRange" ? range : "NOT (" + range + ")");
                        break;
                    default:
                        if (Comparators.TryGetValue(name, out var comparator))
                        {
                            result = And(Input(net, uid, "pre"), Input(net, uid, "in1") + " " + comparator + " " + Input(net, uid, "in2"));
                        }
                        else if (CoilParts.Contains(name))
                        {
                            result = Input(net, uid, "in");
                        }
                        else if (pin == "eno")
                        {
                            // ENO of a box: true when the box was executed without error (approximated by its EN).
                            result = Input(net, uid, "en") ?? "TRUE";
                        }
                        else
                        {
                            var instance = SimaticMlDocumentReader.Child(part, "Instance");
                            result = (part.Name.LocalName == "Call"
                                ? CallHeader(part)
                                : instance != null ? SimaticMlOperands.RenderAccess(instance) : name) + "." + pin;
                        }

                        break;
                }

                return result != null && result.Length > MaxExpressionLength ? "P" + uid + "." + pin : result;
            }
            finally
            {
                net.Visiting.Remove(visitKey);
            }
        }

        private static List<string> InputTerms(Net net, string uid, XElement part)
        {
            if (!net.InputPins.TryGetValue(uid, out var pins))
            {
                return new List<string> { "?" };
            }

            return pins
                .OrderBy(p => p, StringComparer.Ordinal)
                .Select(p => Negate(part, p, Input(net, uid, p)) ?? "?")
                .Select(t => t.Contains(" AND ") && !t.StartsWith("(", StringComparison.Ordinal) ? "(" + t + ")" : t)
                .ToList();
        }

        /// <summary>Expression feeding input <paramref name="pin"/> of part <paramref name="uid"/> (null when unconnected).</summary>
        private static string Input(Net net, string uid, string pin)
        {
            if (!net.Inputs.TryGetValue(Key(uid, pin), out var source))
            {
                return null;
            }

            switch (source.Kind)
            {
                case EndKind.Powerrail:
                    return "TRUE";
                case EndKind.Ident:
                    return Operand(net, source.Uid);
                case EndKind.Name:
                    return net.Parts.ContainsKey(source.Uid) ? Output(net, source.Uid, source.Pin) : "?";
                default:
                    return null;
            }
        }

        private static string Operand(Net net, string uid)
        {
            return net.Operands.TryGetValue(uid, out var text) ? text : "?";
        }

        private static string CallHeader(XElement call)
        {
            var info = SimaticMlDocumentReader.Child(call, "CallInfo");
            var header = "CALL \"" + info?.Attribute("Name")?.Value + "\"";
            var instance = SimaticMlDocumentReader.Child(info, "Instance");
            return instance == null ? header : header + "[" + SimaticMlOperands.RenderAccess(instance) + "]";
        }

        /// <summary>Instance of an instruction box (e.g. TON[#instDelay]), empty for instructions without one.</summary>
        private static string InstanceSuffix(XElement part)
        {
            var instance = SimaticMlDocumentReader.Child(part, "Instance");
            return instance == null ? string.Empty : "[" + SimaticMlOperands.RenderAccess(instance) + "]";
        }

        private static string PartName(XElement part)
        {
            return part.Name.LocalName == "Call" ? "Call" : part.Attribute("Name")?.Value ?? part.Name.LocalName;
        }

        private static bool IsNegated(XElement part, string pin)
        {
            return part.Elements().Any(e => e.Name.LocalName == "Negated" && e.Attribute("Name")?.Value == pin);
        }

        private static string Negate(XElement part, string pin, string expression)
        {
            return expression != null && IsNegated(part, pin) ? "NOT " + Group(expression) : expression;
        }

        private static string And(string power, string condition)
        {
            if (power == null || IsTrue(power))
            {
                return condition;
            }

            return power + " AND " + condition;
        }

        private static string If(string condition)
        {
            return condition == null || IsTrue(condition) ? string.Empty : " IF " + condition;
        }

        private static bool IsTrue(string expression)
        {
            return string.Equals(expression, "TRUE", StringComparison.OrdinalIgnoreCase);
        }

        private static string Group(string expression)
        {
            return expression.Contains(" ") && !expression.StartsWith("(", StringComparison.Ordinal) ? "(" + expression + ")" : expression;
        }

        private static End ToEnd(XElement element)
        {
            switch (element.Name.LocalName)
            {
                case "Powerrail":
                    return new End { Kind = EndKind.Powerrail };
                case "IdentCon":
                    return new End { Kind = EndKind.Ident, Uid = element.Attribute("UId")?.Value };
                case "NameCon":
                    return new End { Kind = EndKind.Name, Uid = element.Attribute("UId")?.Value, Pin = element.Attribute("Name")?.Value };
                default:
                    return new End { Kind = EndKind.Open };
            }
        }

        private static string Key(string uid, string pin)
        {
            return uid + "|" + pin;
        }

        private static void AddPin(Dictionary<string, List<string>> map, string uid, string pin)
        {
            if (!map.TryGetValue(uid, out var pins))
            {
                map[uid] = pins = new List<string>();
            }

            if (!pins.Contains(pin))
            {
                pins.Add(pin);
            }
        }
    }
}
