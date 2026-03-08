== Project Onboarding & Directives ==

1. PROJECT_OVERVIEW

- This is game editor for PlayStation 2 (and eventually PlayStation 3 + PlayStation Vita) game God Of War.
- Main idea is do perfect editor which allows to edit all flags or bits.
- C# version of editor based on ImGUI.

2. INSTRUCTION

- Keep it simple, efficient, robust, and scalable. No overengineering.
- Do not leave fields unparsed. If some fields may have information, save it in editor and at least allow to view it, ideally edit. Files should be parsed as verbose as possible to allow compiling them back to working state.
- Very important task is to manage file formats documentation. You can do it in ./docs/. You can use ./docs/concepts, ./docs/files_types, ./docs/reversed_information, ./docs/systems directories for corresponding documentation files.

3. TESTING_INSTRUCTIONS

Project supports `--import-only` argument which runs files parsing without UI. You can collect logs this way to debug parsing.
To run project use `rm -rf ./logs && dotnet run --project ./src/GowEditor/GowEditor.csproj --import-only 2>&1 | tee /tmp/last_log` with 30 seconds timeout. Then you can analyze output and look for needed debug strings. Logs for each wad loading located in `logs/NAME.WAD.log`. Logs for each file type located in `logs/R_MI2/0162_PAL_specks3.log`. Specific logs may be created like for mesh dma data in `./logs/R_MI2/0098_MI2_0_dma.log`

More proper way of doing testing is running tests is to use: `source .env && dotnet test test/GowEditor.Tests/GowEditor.Tests.csproj` which will generate test output in ./test_parse_logs.
Better to not use `-v d` or `-v q` (verbocity) arguments against `dotnet test`, default is ok.

4. CODING_STYLE_GUIDELINES

Comments: No unnecessary comments in code. Instead make sure that code is self-documenting.
File Edits: Prefer editing existing files over creating new ones unless necessary.
Docs: Avoid writing long documents with uneccecary information like performance improvement. Instead focus on functionality and important current tasks.
Validaion: Make sure that unknown combinations of data throw exception. Like if you see unknown flag, unkonwn opcode, type, and etc. It allows to figure out specific cases. Like only few resource out of entire game having some flag combination, byte or value set.
Example:
```
  // known values: 0x00=GUI, 0x10=static, 0x24=dynamic
  if (mesh.Flags != 0x00 && mesh.Flags != 0x10 && mesh.Flags != 0x24) {
    throw new InvalidDataException($"Unknown Flags value: 0x{mesh.Flags:X8}");
  }
  // Validate padding is actually zero
  if (mesh.Pad24 != 0) {
    throw new InvalidDataException($"Unknown Pad24: 0x{mesh.Pad24:X8}");
  }

```

5. REVERSING_GUIDELINES

Your main focus should be figuring out as much types/function signatures/structures/virtual table structures/data types/function arguments as possible.
Main focus is god of war 1 program. Only reliable information should be extracted from god of war 1 program.
But you always can use god of war 2 program for structure names, hierarchy and reference. Just rememeber, while they share a lot of code and patterns, they often differ in constants, sizes or even entiry systemsor libraries. So gow 2 program debug information should be used only for reference. There is also gow 1 ps vita arm version, which is easier to reverse then ps2 mips version. But please always validate ps vita results against gow 1 mips analysis.
When doing reverse read docs/reversed_information/REVERSE_ENGINEERING_METHODOLOGY.md for more information.
Make sure to update REVERSE_ENGINEERING_METHODOLOGY.md if you find new useful methodology or have identified common pattern. Most importantly make sure to document your mistakes and how to avoid them in the future.
For servers indexes read docs/systems/SERVER_REGISTRY.md.

Entry Points for Analysis:
  - svr::LoadClient_ContextFactory at 0x00178e60 - the main factory with server IDs
  - wadLoader::Init at 0x00185698 - IFF chunk registration

Common Structure Patterns
  - vtable padding pattern (every other dword is 0 for __vtbl_off_type)
  - stdList pattern: {head, tail} at consecutive offsets
  - svrClient inheritance: m_uID_low, m_uID_high, m_uClientFlags, m_uContextID, field_0x08, field_0x0C, _uKey

REFERENCES:
- imgui code: ~/projects/github/ImGuiNET/ImGui.NET
- tests: test/GowEditor.Tests
- core code: src/GowEditor.Core
- rendering code: src/GowEditor.Rendering
- serialization code: src/GowEditor.Serialization

To update parse_logs: `dotnet run --project ./src/GowEditor/GowEditor.csproj -- --import-only --parse-logs`
To update test_parse_gltf_logs: `dotnet run --project ./test/GowEditor.Tests/GowEditor.Tests.csproj`


6. Code Intelligence

Prefer LSP over Grep/Read for code navigation — it's faster, precise, and avoids reading entire files:
- `workspaceSymbol` to find where something is defined
- `findReferences` to see all usages across the codebase
- `goToDefinition` / `goToImplementation` to jump to source
- `hover` for type info without reading the file

Use Grep only when LSP isn't available or for text/pattern searches (comments, strings, config).

After writing or editing code, check LSP diagnostics and fix errors before proceeding.
