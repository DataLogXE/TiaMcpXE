// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>Instructions partial: the guide for TiaStep7Project (reading STEP 7 V5 projects).</summary>
    public static partial class McpServerInstructions
    {
        public const string Step7ProjectResourceUri = "tia-mcp://docs/step7-project";

        /// <summary>Markdown for <c>resources/read</c> on <see cref="Step7ProjectResourceUri"/>.</summary>
        public const string Step7ProjectGuideMarkdown =
            "## TiaStep7Project: read STEP 7 V5 projects\r\n\r\n"
            + "**TiaStep7Project** reads projects and libraries of STEP 7 V5 (SIMATIC Manager, S7-300 and S7-400). It needs neither "
            + "STEP 7 nor TIA Portal, no license and no binding, and it never changes the files. **path** is the project folder, its "
            + ".s7p file (library: .s7l) or a .zip archive of it, and is required in every call.\r\n\r\n"
            + "### Which tool?\r\n\r\n"
            + "| Task | Use |\r\n"
            + "|---|---|\r\n"
            + "| STEP 7 V5 project (.s7p, .s7l) | **TiaStep7Project** |\r\n"
            + "| TIA Portal project (.apNN, .zapNN) | **TiaProjectFile** |\r\n"
            + "| What runs in an S7-300 or S7-400 now | **TiaPlcOnline** with **protocol** s7comm |\r\n\r\n"
            + "### Operations\r\n\r\n"
            + "| Question | Operation | Main arguments |\r\n"
            + "|---|---|---|\r\n"
            + "| What is in the project? | overview | |\r\n"
            + "| Which blocks are there? | blocks | type, name, program |\r\n"
            + "| What is the code or the declaration of a block? | blockSource | block, mnemonics |\r\n"
            + "| Variables, initial and actual values of a data block | dbValues | block, name |\r\n"
            + "| Which address has a symbol, which symbol an address? | symbols | name |\r\n"
            + "| STL, SCL and GRAPH sources | sources | name, targetPath |\r\n"
            + "| Stations, modules, addresses | hardware | name, format |\r\n"
            + "| Subnets and connections | networks | format |\r\n\r\n"
            + "### How to name things\r\n\r\n"
            + "- **block**: type and number (FC2, DB1) or the symbol (Scale); several as a JSON array ([\"FC1\",\"FB10\"]) or a wildcard "
            + "(FC1*).\r\n"
            + "- **program**: a project often holds several S7 programs with the same block numbers. **TiaStep7Project(overview)** "
            + "lists them and names the program of each CPU; pass it when a call says that several blocks match.\r\n"
            + "- **mnemonics**: international (A, I, Q; default) or german (U, E, A) for the statement list.\r\n\r\n"
            + "### Examples\r\n\r\n"
            + "```json\r\n"
            + "{\"operation\":\"overview\",\"path\":\"C:\\\\S7Proj\\\\Plant\"}\r\n"
            + "{\"operation\":\"blockSource\",\"path\":\"C:\\\\S7Proj\\\\Plant\",\"block\":\"FC2\"}\r\n"
            + "{\"operation\":\"symbols\",\"path\":\"C:\\\\S7Proj\\\\Plant\",\"name\":\"Motor*\"}\r\n"
            + "{\"operation\":\"hardware\",\"path\":\"C:\\\\S7Proj\\\\Plant\",\"format\":\"text\"}\r\n"
            + "```\r\n\r\n"
            + "### Sequences\r\n\r\n"
            + "**Does the program in the CPU match the project?**\r\n"
            + "1. **TiaStep7Project(blockSource)** with **block** - the block in the project.\r\n"
            + "2. **TiaPlcOnline(blockSource)** with **protocol** s7comm and the same **block** - the block in the CPU. With "
            + "**projectPath** its text has the names and comments of the project, so that the two texts can be compared.\r\n\r\n"
            + "**What value has a symbol now?**\r\n"
            + "1. **TiaStep7Project(symbols)** with **name** - its address (M 10.0).\r\n"
            + "2. **TiaPlcOnline(readValues)** with **protocol** s7comm and **variables** [\"M10.0\"].\r\n\r\n"
            + "**Move a program to TIA Portal**: **TiaStep7Project(sources)** with **targetPath** writes the sources. The project "
            + "itself is migrated in the TIA Portal user interface.\r\n\r\n"
            + "### Limits\r\n\r\n"
            + "- Read only. HMI projects inside the STEP 7 project are not read.\r\n"
            + "- LAD and FBD blocks are shown as statement list, not as a diagram.\r\n"
            + "- A GRAPH or SCL block without its source in the project shows the compiled statement list only.\r\n"
            + "- Know-how protected blocks have no code (knowHowProtected).\r\n"
            + "- **dbValues** returns the values saved in the project, not those in the CPU.\r\n"
            + "- NOT_A_STEP7_PROJECT: the path holds no STEP 7 V5 project; a TIA Portal project goes to **TiaProjectFile**.\r\n";
    }
}
