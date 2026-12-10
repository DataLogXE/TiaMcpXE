# Release notes

One Markdown file per version, named `<Version>.md` (e.g. `0.1.2.md`), committed before the tag `v<Version>` is pushed.
`scripts/Pack-TiaMcpUI.ps1` passes it to `vpk pack` (update dialog) and writes it as the body of the GitHub release.
Without the file the notes are generated from the commit subjects since the previous `v*` tag.
