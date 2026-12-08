// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Rebuilds STL text from a StatementList network (schema SW.PlcBlocks.STL_v5.xsd): one line per StlStatement as
    /// <c>label: mnemonic operand // comment</c> with the international mnemonics, and records operand uses and block
    /// calls with their 1-based line. The export names instructions by token (Assign, Rise, A_BRACK, ...); the text is
    /// for reading, not a source that TIA imports.
    /// </summary>
    internal static class SimaticMlStlRenderer
    {
        /// <summary>International mnemonic of the tokens whose name differs from it; all others are their own mnemonic.</summary>
        private static readonly Dictionary<string, string> Mnemonics = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Assign"] = "=", ["Rise"] = "FP", ["Fall"] = "FN",
            ["Extend"] = "SE", ["Free"] = "FR", ["OffDelay"] = "SF", ["Retentive"] = "SS", ["OnDelay"] = "SD", ["Pulse"] = "SP",
            ["OPEN_DB"] = "OPN", ["OPEN_DI"] = "OPN DI",
            ["LT_I"] = "<I", ["LT_R"] = "<R", ["LT_D"] = "<D", ["LE_I"] = "<=I", ["LE_R"] = "<=R", ["LE_D"] = "<=D",
            ["EQ_I"] = "==I", ["EQ_R"] = "==R", ["EQ_D"] = "==D", ["GE_I"] = ">=I", ["GE_R"] = ">=R", ["GE_D"] = ">=D",
            ["GT_I"] = ">I", ["GT_R"] = ">R", ["GT_D"] = ">D", ["NE_I"] = "<>I", ["NE_R"] = "<>R", ["NE_D"] = "<>D",
            ["ADD"] = "+", ["SRSD"] = "SSD", ["SRSW"] = "SSI", ["ADDAR1"] = "+AR1", ["ADDAR2"] = "+AR2",
            ["XW"] = "XOW", ["XD"] = "XOD",
            ["A_BRACK"] = "A(", ["AN_BRACK"] = "AN(", ["O_BRACK"] = "O(", ["ON_BRACK"] = "ON(", ["X_BRACK"] = "X(", ["XN_BRACK"] = "XN(",
            ["BRACKET"] = ")", ["MCR_BRACK"] = "MCR(", ["BRACK_MCR"] = ")MCR",
            ["INV_I"] = "INVI", ["NEG_I"] = "NEGI", ["INV_D"] = "INVD", ["NEG_D"] = "NEGD", ["NEG_R"] = "NEGR", ["ABS_R"] = "ABS",
            ["RND_M"] = "RND-", ["RND_P"] = "RND+", ["TAR1_ACCU1"] = "TAR1", ["TAR2_ACCU1"] = "TAR2",
            ["ADD_I"] = "+I", ["SUB_I"] = "-I", ["MUL_I"] = "*I", ["DIV_I"] = "/I",
            ["ADD_D"] = "+D", ["SUB_D"] = "-D", ["MUL_D"] = "*D", ["DIV_D"] = "/D", ["MOD_D"] = "MOD",
            ["ADD_R"] = "+R", ["SUB_R"] = "-R", ["MUL_R"] = "*R", ["DIV_R"] = "/R",
            ["L_DBLG"] = "L DBLG", ["L_DILG"] = "L DILG", ["L_DBNO"] = "L DBNO", ["L_DINO"] = "L DINO",
            ["CAC"] = "TAK", ["NEG"] = "NOT", ["NOP_0"] = "NOP 0", ["NOP_1"] = "NOP 1",
            ["LAR1_ACCU1"] = "LAR1", ["LAR1_AR2"] = "LAR1 AR2", ["LAR2_ACCU1"] = "LAR2", ["TAR1_AR2"] = "TAR1 AR2",
            ["COMMENT"] = string.Empty, ["EMPTY_LINE"] = string.Empty
        };

        private static readonly HashSet<string> WritingTokens = new HashSet<string>(StringComparer.Ordinal)
        {
            "Assign", "S", "R", "T", "Extend", "Free", "OffDelay", "Retentive", "OnDelay", "Pulse", "CU", "CD"
        };

        private static readonly HashSet<string> ReadWriteTokens = new HashSet<string>(StringComparer.Ordinal) { "Rise", "Fall" };

        private static readonly HashSet<string> CallTokens = new HashSet<string>(StringComparer.Ordinal) { "CALL", "UC", "CC" };

        private static readonly Dictionary<string, string> StatuswordBits = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EQ"] = "==0", ["NE"] = "<>0", ["GT"] = ">0", ["LT"] = "<0", ["GE"] = ">=0", ["LE"] = "<=0"
        };

        private static readonly Dictionary<string, string> Areas = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Input"] = "I", ["Output"] = "Q", ["Memory"] = "M", ["PeripheryInput"] = "PI", ["PeripheryOutput"] = "PQ",
            ["DB"] = "DB", ["DI"] = "DI", ["Local"] = "L", ["Timer"] = "T", ["Counter"] = "C", ["FB"] = "FB", ["FC"] = "FC",
            ["None"] = string.Empty
        };

        public static void Render(XElement statementList, SimaticMlNetwork network)
        {
            var lines = new List<string>();
            foreach (var statement in statementList.Elements().Where(e => e.Name.LocalName == "StlStatement"))
            {
                lines.Add(RenderStatement(statement, network, lines.Count + 1));
            }

            network.Stl = string.Join("\n", lines).TrimEnd();
        }

        private static string RenderStatement(XElement statement, SimaticMlNetwork network, int line)
        {
            var sb = new StringBuilder();
            var label = SimaticMlDocumentReader.Child(SimaticMlDocumentReader.Child(statement, "LabelDeclaration"), "Label")?.Attribute("Name")?.Value;
            if (!string.IsNullOrEmpty(label))
            {
                sb.Append(label).Append(": ");
            }

            var stlToken = SimaticMlDocumentReader.Child(statement, "StlToken");
            var token = stlToken?.Attribute("Text")?.Value ?? string.Empty;
            sb.Append(Mnemonics.TryGetValue(token, out var mnemonic) ? mnemonic : token);

            // NOP 0, L STW: the second word is its own Token only when a comment separates it from the instruction.
            var separated = SimaticMlDocumentReader.Child(stlToken, "Token")?.Attribute("Text")?.Value;
            if (!string.IsNullOrEmpty(separated))
            {
                sb.Append(' ').Append(separated);
            }

            var access = SimaticMlDocumentReader.Child(statement, "Access");
            if (access != null)
            {
                var operand = RenderOperand(access, token, network, line);
                if (!string.IsNullOrEmpty(operand))
                {
                    sb.Append(sb.Length > 0 && sb[sb.Length - 1] != ' ' ? " " : string.Empty).Append(operand);
                }
            }

            var comment = string.Join(" ", CommentTexts(statement));
            if (comment.Length > 0)
            {
                sb.Append(sb.Length > 0 && sb[sb.Length - 1] != ' ' ? " " : string.Empty).Append("// ").Append(comment);
            }

            return sb.ToString().TrimEnd();
        }

        /// <summary>Texts of the line comments and comments of a statement in document order, without nested repeats.</summary>
        private static IEnumerable<string> CommentTexts(XElement statement)
        {
            foreach (var comment in statement.Descendants().Where(e => e.Name.LocalName == "LineComment" || e.Name.LocalName == "Comment"))
            {
                if (comment.Ancestors().TakeWhile(a => a != statement).Any(a => a.Name.LocalName == "LineComment" || a.Name.LocalName == "Comment"))
                {
                    continue;
                }

                var text = string.Concat(comment.Descendants()
                    .Where(e => e.Name.LocalName == "Text" || e.Name.LocalName == "MultiLanguageText")
                    .Select(e => e.Value)).Trim();
                if (text.Length > 0)
                {
                    yield return text;
                }
            }
        }

        private static string RenderOperand(XElement access, string token, SimaticMlNetwork network, int line)
        {
            var scope = access.Attribute("Scope")?.Value;
            var callInfo = SimaticMlDocumentReader.Child(access, "CallInfo");
            if (callInfo != null)
            {
                return RenderCall(callInfo, network, line);
            }

            var instruction = SimaticMlDocumentReader.Child(access, "Instruction");
            if (instruction != null)
            {
                return instruction.Attribute("Name")?.Value + RenderParameters(instruction, network, line);
            }

            var text = RenderAccess(access);
            if (IsVariableScope(scope) && !string.IsNullOrEmpty(text))
            {
                AddUse(network, text, AccessOf(token), line);
                foreach (var index in access.Descendants().Where(e => e.Name.LocalName == "Access" && IsVariableScope(e.Attribute("Scope")?.Value)))
                {
                    AddUse(network, RenderAccess(index), SimaticMlOperandUse.Read, line);
                }
            }

            return text;
        }

        private static string RenderAccess(XElement access)
        {
            switch (access.Attribute("Scope")?.Value)
            {
                case "Label":
                    return SimaticMlDocumentReader.Child(access, "Label")?.Attribute("Name")?.Value;
                case "Statusword":
                    var combination = SimaticMlDocumentReader.Child(access, "Statusword")?.Attribute("Combination")?.Value;
                    return combination != null && StatuswordBits.TryGetValue(combination, out var bit) ? bit : combination;
            }

            var indirect = SimaticMlDocumentReader.Child(access, "Indirect");
            if (indirect != null)
            {
                return RenderIndirect(indirect);
            }

            var address = SimaticMlDocumentReader.Child(access, "Address");
            if (address != null)
            {
                return RenderAddress(address);
            }

            var constant = SimaticMlDocumentReader.Child(access, "Constant");
            if (constant != null && SimaticMlDocumentReader.Child(constant, "ConstantValue") != null)
            {
                return SimaticMlDocumentReader.Child(constant, "ConstantValue").Value;
            }

            return SimaticMlOperands.RenderAccess(access);
        }

        /// <summary>
        /// Absolute address, e.g. %I0.1, %MW10, %DB12.DBX0.0, %T5. BitOffset is byte * 8 + bit; for timers, counters and
        /// blocks it is the number.
        /// </summary>
        internal static string RenderAddress(XElement address)
        {
            var area = address.Attribute("Area")?.Value ?? string.Empty;
            var prefix = Areas.TryGetValue(area, out var a) ? a : area;
            var type = address.Attribute("Type")?.Value;
            int.TryParse(address.Attribute("BitOffset")?.Value, out var offset);
            var block = address.Attribute("BlockNumber")?.Value;
            if (area == "Timer" || area == "Counter" || area == "FB" || area == "FC"
                || ((area == "DB" || area == "DI") && (type == null || type.StartsWith("Block_", StringComparison.Ordinal))))
            {
                // OPN %DB5 exports as Area DB, Type Block_DB, BlockNumber 5 without BitOffset (V21 export).
                return "%" + prefix + (string.IsNullOrEmpty(block) ? offset.ToString() : block);
            }

            var width = WidthLetter(type);
            var position = width == null ? offset / 8 + "." + offset % 8 : (offset / 8).ToString();
            if (area == "DB" || area == "DI")
            {
                return "%" + (string.IsNullOrEmpty(block) ? string.Empty : "DB" + block + ".") + prefix + (width ?? "X") + position;
            }

            return "%" + prefix + width + position;
        }

        /// <summary>B, W or D for byte, word and double word types; null for Bool (bit access) and unknown types.</summary>
        private static string WidthLetter(string type)
        {
            switch ((type ?? string.Empty).ToLowerInvariant())
            {
                case "byte":
                case "char":
                case "sint":
                case "usint":
                    return "B";
                case "word":
                case "int":
                case "uint":
                case "s5time":
                case "date":
                    return "W";
                case "dword":
                case "dint":
                case "udint":
                case "real":
                case "time":
                case "time_of_day":
                case "tod":
                    return "D";
                default:
                    return null;
            }
        }

        /// <summary>
        /// Indirect address: register indirect as DBX [AR1, P#2.0], memory indirect as MW [#pointer] (schema: Width, Area,
        /// Register and BitOffset attributes, the pointer operand as nested Access).
        /// </summary>
        private static string RenderIndirect(XElement indirect)
        {
            var area = indirect.Attribute("Area")?.Value ?? "None";
            var prefix = Areas.TryGetValue(area, out var a) ? a : area;
            string width;
            switch (indirect.Attribute("Width")?.Value)
            {
                case "Bit":
                    width = area == "DB" || area == "DI" ? "X" : string.Empty;
                    break;
                case "Byte":
                    width = "B";
                    break;
                case "Word":
                    width = "W";
                    break;
                case "Double":
                    width = "D";
                    break;
                default:
                    width = string.Empty;
                    break;
            }

            var parts = new List<string>();
            var register = indirect.Attribute("Register")?.Value;
            if (!string.IsNullOrEmpty(register))
            {
                parts.Add(register);
            }

            var pointer = SimaticMlDocumentReader.Child(indirect, "Access");
            if (pointer != null)
            {
                parts.Add(RenderAccess(pointer));
            }
            else if (int.TryParse(indirect.Attribute("BitOffset")?.Value, out var offset))
            {
                parts.Add("P#" + offset / 8 + "." + offset % 8);
            }

            return (prefix + width + " [" + string.Join(", ", parts) + "]").TrimStart();
        }

        private static string RenderCall(XElement callInfo, SimaticMlNetwork network, int line)
        {
            var name = callInfo.Attribute("Name")?.Value;
            var instance = SimaticMlDocumentReader.Child(callInfo, "Instance");
            var instanceText = instance == null ? null : SimaticMlOperands.RenderAccess(instance);
            var call = SimaticMlCall.FromCallInfo(callInfo);
            if (call != null)
            {
                call.Line = line;
                network.Calls.Add(call);
                AddUse(network, "\"" + call.Callee + "\"", SimaticMlOperandUse.Call, line);
                if (call.Instance != null)
                {
                    AddUse(network, call.Instance, SimaticMlOperandUse.Call, line);
                }
            }

            var head = string.IsNullOrEmpty(name)
                ? instanceText
                : "\"" + name + "\"" + (string.IsNullOrEmpty(instanceText) ? string.Empty : ", " + instanceText);
            return head + RenderParameters(callInfo, network, line);
        }

        private static string RenderParameters(XElement owner, SimaticMlNetwork network, int line)
        {
            var parameters = new List<string>();
            foreach (var parameter in owner.Elements().Where(e => e.Name.LocalName == "Parameter" || e.Name.LocalName == "NamelessParameter"))
            {
                var value = parameter.Elements().FirstOrDefault(e => e.Name.LocalName == "Access");
                if (value == null)
                {
                    continue;
                }

                var text = RenderAccess(value);
                var section = parameter.Attribute("Section")?.Value;
                if (IsVariableScope(value.Attribute("Scope")?.Value) && !string.IsNullOrEmpty(text))
                {
                    AddUse(network, text, section == "Output" ? SimaticMlOperandUse.Write : SimaticMlOperandUse.Argument, line);
                }

                var name = parameter.Attribute("Name")?.Value;
                parameters.Add(string.IsNullOrEmpty(name) ? text : name + " := " + text);
            }

            return parameters.Count == 0 ? string.Empty : "(" + string.Join(", ", parameters) + ")";
        }

        private static bool IsVariableScope(string scope)
        {
            return scope == "GlobalVariable" || scope == "LocalVariable" || scope == "GlobalConstant" || scope == "LocalConstant"
                || scope == "Address";
        }

        private static string AccessOf(string token)
        {
            if (WritingTokens.Contains(token))
            {
                return SimaticMlOperandUse.Write;
            }

            if (ReadWriteTokens.Contains(token))
            {
                return SimaticMlOperandUse.ReadWrite;
            }

            return CallTokens.Contains(token) ? SimaticMlOperandUse.Call : SimaticMlOperandUse.Read;
        }

        private static void AddUse(SimaticMlNetwork network, string operand, string access, int line)
        {
            if (string.IsNullOrEmpty(operand)
                || network.Uses.Any(u => u.Line == line && u.Access == access && string.Equals(u.Operand, operand, StringComparison.Ordinal)))
            {
                return;
            }

            network.Uses.Add(new SimaticMlOperandUse { Operand = operand, Access = access, Line = line });
        }
    }
}
