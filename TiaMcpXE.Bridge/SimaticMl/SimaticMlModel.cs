// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Parsed SimaticML export of one PLC object (block, tag table, or PLC data type).</summary>
    internal sealed class SimaticMlDocument
    {
        /// <summary>block | tagTable | type</summary>
        public string Kind;
        public string EngineeringVersion;
        public SimaticMlBlock Block;
        public SimaticMlTagTable TagTable;
        public SimaticMlType Type;
    }

    /// <summary>Texts per culture (e.g. de-DE → text); empty texts are omitted.</summary>
    internal sealed class SimaticMlText : Dictionary<string, string>
    {
        public SimaticMlText()
            : base(StringComparer.OrdinalIgnoreCase)
        {
        }
    }

    internal sealed class SimaticMlBlock
    {
        /// <summary>OB, FB, FC, GlobalDB, InstanceDB, ArrayDB, ...</summary>
        public string BlockType;
        public string Name;
        public string Namespace;
        public int? Number;
        public string Language;
        public string MemoryLayout;
        public string SecondaryType;
        public string InstanceOfName;
        public string HeaderAuthor;
        public string HeaderFamily;
        public string HeaderName;
        public string HeaderVersion;
        public SimaticMlText Title = new SimaticMlText();
        public SimaticMlText Comment = new SimaticMlText();
        public List<SimaticMlSection> Interface = new List<SimaticMlSection>();
        public List<SimaticMlNetwork> Networks = new List<SimaticMlNetwork>();
    }

    internal sealed class SimaticMlSection
    {
        public string Name;
        public List<SimaticMlMember> Members = new List<SimaticMlMember>();
    }

    internal sealed class SimaticMlMember
    {
        public string Name;
        public string Datatype;
        public string Remanence;

        /// <summary>True when TIA marks the member (or its comment) as informative, i.e. inherited from a type.</summary>
        public bool Informative;
        public string StartValue;
        public SimaticMlText Comment = new SimaticMlText();
        public List<SimaticMlMember> Members = new List<SimaticMlMember>();

        /// <summary>First array element start values (path → value); see <see cref="SubelementCount"/>.</summary>
        public List<KeyValuePair<string, string>> Subelements = new List<KeyValuePair<string, string>>();
        public int SubelementCount;
    }

    internal sealed class SimaticMlCodeText
    {
        public int Line;
        public string Text;
    }

    /// <summary>One operand occurrence in network code (variable, constant, or called block).</summary>
    internal sealed class SimaticMlOperandUse
    {
        public const string Read = "read";
        public const string Write = "write";
        public const string ReadWrite = "readWrite";

        /// <summary>Actual parameter of a block call passed with := (Input or InOut; the callee may write it).</summary>
        public const string Argument = "arg";

        /// <summary>Called block or its instance (DB or multi-instance).</summary>
        public const string Call = "call";

        /// <summary>Operand in TIA notation, e.g. "Data_DB".run or #values[#i].</summary>
        public string Operand;
        public string Access;

        /// <summary>1-based SCL or STL line (SCL and STL networks only).</summary>
        public int? Line;

        /// <summary>0-based index into <see cref="SimaticMlNetwork.Statements"/> (LAD/FBD networks only).</summary>
        public int? Statement;
    }

    /// <summary>Call of a user block (CallInfo) in network code, with its instance for FB calls.</summary>
    internal sealed class SimaticMlCall
    {
        public const string InstanceDb = "instanceDb";

        /// <summary>Instance declared in the caller's interface (multi-instance or parameter instance).</summary>
        public const string MultiInstance = "multiInstance";

        /// <summary>Called block name without quotes.</summary>
        public string Callee;

        /// <summary>FB or FC (CallInfo BlockType).</summary>
        public string BlockType;

        /// <summary>Instance in TIA notation, e.g. "Worker_DB" or #instWorker; null for FC calls.</summary>
        public string Instance;

        /// <summary><see cref="InstanceDb"/> or <see cref="MultiInstance"/>; null without instance.</summary>
        public string InstanceKind;

        /// <summary>1-based SCL line (SCL networks only).</summary>
        public int? Line;

        /// <summary>0-based index into <see cref="SimaticMlNetwork.Statements"/> (LAD/FBD networks only).</summary>
        public int? Statement;

        /// <summary>Reads Name, BlockType and Instance of a CallInfo element; null when it names no block.</summary>
        public static SimaticMlCall FromCallInfo(XElement callInfo)
        {
            if (callInfo == null)
            {
                return null;
            }

            var instance = SimaticMlDocumentReader.Child(callInfo, "Instance");
            var call = new SimaticMlCall
            {
                Callee = callInfo.Attribute("Name")?.Value,
                BlockType = callInfo.Attribute("BlockType")?.Value,
                Instance = instance == null ? null : SimaticMlOperands.RenderAccess(instance),
                InstanceKind = instance == null
                    ? null
                    : instance.Attribute("Scope")?.Value == "GlobalVariable" ? InstanceDb : MultiInstance
            };
            if (string.IsNullOrEmpty(call.Callee) && call.BlockType == "FC" && call.InstanceKind == InstanceDb)
            {
                // SCL FC calls without a Name attribute carry the FC itself as global "instance".
                call.Callee = call.Instance.Trim('"');
                call.Instance = null;
                call.InstanceKind = null;
            }

            return string.IsNullOrEmpty(call.Callee) ? null : call;
        }
    }

    internal sealed class SimaticMlNetwork
    {
        /// <summary>1-based network number as shown in TIA Portal.</summary>
        public int Index;
        public string Language;

        /// <summary>scl | flgnet | stl | graph | empty | other</summary>
        public string SourceKind;
        public SimaticMlText Title = new SimaticMlText();
        public SimaticMlText Comment = new SimaticMlText();
        public string Scl;

        /// <summary>STL text, one line per statement (international mnemonics); STL networks only.</summary>
        public string Stl;
        public List<string> Statements = new List<string>();
        public List<SimaticMlCodeText> CodeComments = new List<SimaticMlCodeText>();
        public List<SimaticMlCodeText> StringConstants = new List<SimaticMlCodeText>();
        public List<SimaticMlOperandUse> Uses = new List<SimaticMlOperandUse>();
        public List<SimaticMlCall> Calls = new List<SimaticMlCall>();
        public List<string> Warnings = new List<string>();

        /// <summary>True when the network contains no code (no statements and no SCL text).</summary>
        public bool IsEmpty =>
            SourceKind == "empty"
            || ((SourceKind == "flgnet" || SourceKind == "scl") && Statements.Count == 0 && string.IsNullOrWhiteSpace(Scl))
            || (SourceKind == "stl" && string.IsNullOrWhiteSpace(Stl));
    }

    internal sealed class SimaticMlTagTable
    {
        public string Name;
        public List<SimaticMlTag> Tags = new List<SimaticMlTag>();
        public List<SimaticMlTag> UserConstants = new List<SimaticMlTag>();
    }

    /// <summary>PLC tag or user constant (<see cref="Value"/> only for constants).</summary>
    internal sealed class SimaticMlTag
    {
        public string Name;
        public string DataType;
        public string Address;
        public string Value;
        public SimaticMlText Comment = new SimaticMlText();
    }

    internal sealed class SimaticMlType
    {
        public string Name;
        public string Namespace;
        public SimaticMlText Title = new SimaticMlText();
        public SimaticMlText Comment = new SimaticMlText();
        public List<SimaticMlSection> Interface = new List<SimaticMlSection>();
    }
}
