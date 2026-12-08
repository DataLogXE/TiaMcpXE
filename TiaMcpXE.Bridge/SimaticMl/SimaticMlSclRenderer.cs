// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Rebuilds SCL source text from a StructuredText network (tokens, blanks, new lines, operands, calls, comments)
    /// and records code comments and string constants with their 1-based line numbers.
    /// </summary>
    internal static class SimaticMlSclRenderer
    {
        public static void Render(XElement structuredText, SimaticMlNetwork network)
        {
            var context = new Context(network);
            foreach (var child in structuredText.Elements())
            {
                RenderNode(child, context);
            }

            network.Scl = context.Text.ToString().TrimEnd();
        }

        private sealed class Context
        {
            public Context(SimaticMlNetwork network)
            {
                Network = network;
            }

            public SimaticMlNetwork Network { get; }

            public StringBuilder Text { get; } = new StringBuilder();

            public int Line { get; private set; } = 1;

            public void Append(string value)
            {
                if (string.IsNullOrEmpty(value))
                {
                    return;
                }

                Text.Append(value);
                Line += value.Count(c => c == '\n');
            }
        }

        private static void RenderNode(XElement element, Context context)
        {
            switch (element.Name.LocalName)
            {
                case "Token":
                    context.Append(element.Attribute("Text")?.Value);
                    return;
                case "Blank":
                    context.Append(new string(' ', Count(element)));
                    return;
                case "NewLine":
                    context.Append(new string('\n', Count(element)));
                    return;
                case "LineComment":
                    RenderComment(element, context, "//", string.Empty);
                    return;
                case "Comment":
                    RenderComment(element, context, "(*", "*)");
                    return;
                case "Access":
                    RenderAccess(element, context);
                    return;
                case "Parameter":
                    context.Append(element.Attribute("Name")?.Value);
                    RenderChildren(element, context);
                    return;
                case "CallInfo":
                    RenderCallInfo(element, context);
                    return;
                case "Instruction":
                    context.Append(element.Attribute("Name")?.Value);
                    RenderChildren(element, context);
                    return;
                case "Text":
                    context.Append(element.Value);
                    return;
                case "TemplateValue":
                case "ConstantType":
                    return;
                default:
                    RenderChildren(element, context);
                    return;
            }
        }

        private static void RenderChildren(XElement element, Context context)
        {
            foreach (var child in element.Elements())
            {
                RenderNode(child, context);
            }
        }

        private static void RenderComment(XElement element, Context context, string open, string close)
        {
            var text = string.Concat(element.Elements().Where(e => e.Name.LocalName == "Text").Select(e => e.Value));
            context.Network.CodeComments.Add(new SimaticMlCodeText { Line = context.Line, Text = text.Trim() });
            context.Append(open + text + close);
        }

        private static void RenderCallInfo(XElement callInfo, Context context)
        {
            var instance = SimaticMlDocumentReader.Child(callInfo, "Instance");
            context.Append(instance != null
                ? SimaticMlOperands.RenderAccess(instance)
                : "\"" + callInfo.Attribute("Name")?.Value + "\"");
            foreach (var child in callInfo.Elements().Where(e => e.Name.LocalName != "Instance"))
            {
                RenderNode(child, context);
            }
        }

        private static void RenderAccess(XElement access, Context context)
        {
            var scope = access.Attribute("Scope")?.Value;
            if (scope == "Call")
            {
                AddCallUses(SimaticMlDocumentReader.Child(access, "CallInfo"), context);
                RenderChildren(access, context);
                return;
            }

            var text = SimaticMlOperands.RenderAccess(access);
            if ((scope == "LiteralConstant" || scope == "TypedConstant") && SimaticMlOperands.IsStringLiteral(text))
            {
                context.Network.StringConstants.Add(new SimaticMlCodeText { Line = context.Line, Text = text });
            }

            if (SimaticMlOperands.IsOperandScope(scope))
            {
                AddUse(context, text, AccessOf(access));
                foreach (var index in access.Descendants().Where(e => e.Name.LocalName == "Access" && SimaticMlOperands.IsOperandScope(e.Attribute("Scope")?.Value)))
                {
                    AddUse(context, SimaticMlOperands.RenderAccess(index), SimaticMlOperandUse.Read);
                }
            }

            context.Append(text);
        }

        private static void AddCallUses(XElement callInfo, Context context)
        {
            if (callInfo == null)
            {
                return;
            }

            var callee = callInfo.Attribute("Name")?.Value;
            if (!string.IsNullOrEmpty(callee))
            {
                AddUse(context, "\"" + callee + "\"", SimaticMlOperandUse.Call);
            }

            var instance = SimaticMlDocumentReader.Child(callInfo, "Instance");
            if (instance != null)
            {
                AddUse(context, SimaticMlOperands.RenderAccess(instance), SimaticMlOperandUse.Call);
            }

            var call = SimaticMlCall.FromCallInfo(callInfo);
            if (call != null)
            {
                call.Line = context.Line;
                context.Network.Calls.Add(call);
            }
        }

        private static void AddUse(Context context, string operand, string access)
        {
            var uses = context.Network.Uses;
            if (string.IsNullOrEmpty(operand)
                || uses.Any(u => u.Line == context.Line && u.Access == access && string.Equals(u.Operand, operand, StringComparison.Ordinal)))
            {
                return;
            }

            uses.Add(new SimaticMlOperandUse { Operand = operand, Access = access, Line = context.Line });
        }

        /// <summary>
        /// Write when the operand is followed by an assignment token or passed to an output (=&gt;); arg for := parameters
        /// of block calls (Input or InOut); read otherwise.
        /// </summary>
        private static string AccessOf(XElement access)
        {
            var parent = access.Parent;
            if (parent?.Name.LocalName == "Parameter")
            {
                if (parent.Elements().Any(e => e.Name.LocalName == "Token" && e.Attribute("Text")?.Value == "=>"))
                {
                    return SimaticMlOperandUse.Write;
                }

                return parent.Parent?.Name.LocalName == "CallInfo" ? SimaticMlOperandUse.Argument : SimaticMlOperandUse.Read;
            }

            var next = access.ElementsAfterSelf()
                .FirstOrDefault(e => e.Name.LocalName != "Blank" && e.Name.LocalName != "NewLine"
                    && e.Name.LocalName != "LineComment" && e.Name.LocalName != "Comment");
            switch (next?.Name.LocalName == "Token" ? next.Attribute("Text")?.Value : null)
            {
                case ":=":
                case "?=":
                    return SimaticMlOperandUse.Write;
                case "+=":
                case "-=":
                case "*=":
                case "/=":
                    return SimaticMlOperandUse.ReadWrite;
                default:
                    return SimaticMlOperandUse.Read;
            }
        }

        private static int Count(XElement element)
        {
            return int.TryParse(element.Attribute("Num")?.Value, out var n) && n > 0 ? n : 1;
        }
    }

    /// <summary>Operand rendering shared by the SCL and LAD/FBD renderers (TIA notation: #local, "Global".member, "CONST").</summary>
    internal static class SimaticMlOperands
    {
        public static string RenderAccess(XElement access)
        {
            var scope = access.Attribute("Scope")?.Value;
            switch (scope)
            {
                // Call instances (CallInfo/Instance) list their components without a Symbol wrapper.
                case "LocalVariable":
                    return "#" + RenderSymbol(SimaticMlDocumentReader.Child(access, "Symbol") ?? access, quoteFirst: false);
                case "GlobalVariable":
                    return RenderSymbol(SimaticMlDocumentReader.Child(access, "Symbol") ?? access, quoteFirst: true);
                case "LiteralConstant":
                case "TypedConstant":
                    return SimaticMlDocumentReader.Child(SimaticMlDocumentReader.Child(access, "Constant"), "ConstantValue")?.Value
                        ?? access.Value;
                case "LocalConstant":
                    return "#" + SimaticMlDocumentReader.Child(access, "Constant")?.Attribute("Name")?.Value;
                case "GlobalConstant":
                    return "\"" + SimaticMlDocumentReader.Child(access, "Constant")?.Attribute("Name")?.Value + "\"";
                case "PredefinedVariable":
                case "Label":
                    return access.Elements().FirstOrDefault()?.Attribute("Name")?.Value;
                case "Address":
                    var address = SimaticMlDocumentReader.Child(access, "Address");
                    return address == null ? access.Value : "%" + address.Attribute("Area")?.Value + address.Attribute("BitOffset")?.Value;
                default:
                    var symbol = SimaticMlDocumentReader.Child(access, "Symbol");
                    return symbol != null ? RenderSymbol(symbol, quoteFirst: false) : access.Value;
            }
        }

        /// <summary>True for variable and named-constant accesses; false for literals, labels, and call wrappers.</summary>
        public static bool IsOperandScope(string scope)
        {
            return !string.IsNullOrEmpty(scope)
                && scope != "LiteralConstant" && scope != "TypedConstant" && scope != "Label" && scope != "Call";
        }

        public static bool IsStringLiteral(string text)
        {
            return !string.IsNullOrEmpty(text)
                && (text.StartsWith("'", StringComparison.Ordinal)
                    || text.StartsWith("STRING#'", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith("WSTRING#'", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// SCL symbols carry their own "." / "[" "]" tokens; LAD/FBD symbols only components (array index as nested access).
        /// </summary>
        private static string RenderSymbol(XElement symbol, bool quoteFirst)
        {
            if (symbol == null)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            var hasTokens = symbol.Elements().Any(e => e.Name.LocalName == "Token");
            var first = true;
            foreach (var child in symbol.Elements())
            {
                switch (child.Name.LocalName)
                {
                    case "Component":
                        if (!hasTokens && !first)
                        {
                            sb.Append('.');
                        }

                        sb.Append(RenderComponent(child, quote: (first && quoteFirst) || IsTrue(child.Attribute("HasQuotes")?.Value), hasTokens));
                        first = false;
                        break;
                    case "Token":
                        sb.Append(child.Attribute("Text")?.Value);
                        break;
                    case "Access":
                        sb.Append(RenderAccess(child));
                        break;
                }
            }

            return sb.ToString();
        }

        private static string RenderComponent(XElement component, bool quote, bool tokenized)
        {
            var name = component.Attribute("Name")?.Value ?? string.Empty;
            var sb = new StringBuilder(quote ? "\"" + name + "\"" : name);
            if (tokenized)
            {
                foreach (var child in component.Elements())
                {
                    if (child.Name.LocalName == "Token")
                    {
                        sb.Append(child.Attribute("Text")?.Value);
                    }
                    else if (child.Name.LocalName == "Access")
                    {
                        sb.Append(RenderAccess(child));
                    }
                    else if (child.Name.LocalName == "Blank")
                    {
                        sb.Append(' ');
                    }
                }

                return sb.ToString();
            }

            var indexes = component.Elements().Where(e => e.Name.LocalName == "Access").Select(RenderAccess).ToList();
            if (indexes.Count > 0)
            {
                sb.Append('[').Append(string.Join(",", indexes)).Append(']');
            }

            return sb.ToString();
        }

        private static bool IsTrue(string value)
        {
            return string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }
    }
}
