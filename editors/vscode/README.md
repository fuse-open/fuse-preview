# Fuse Preview for VS Code

Makes the outline of [fuse-preview](https://github.com/fuse-open/fuse-preview)'s
design mode follow the cursor: while a preview runs with design mode on, moving
the cursor in a UX file outlines the element it is in, in every app connected.

- **Fuse Preview: Start Preview** starts a preview of the project in a terminal,
  where its keys work (`d` for design mode).
- **Fuse Preview: Design Mode On / Off** turn design mode on and off.

It runs `fuse-preview lsp` for `.ux` files, so fuse-preview has to be installed
(`npm install -g @fuse-open/fuse-preview`). To run another one, such as a build
from source, set `fusePreview.command`, e.g.
`["dotnet", "/path/to/fuse-preview.dll"]`.

It works next to the Fuse Open extension, which serves Fuse Studio.

## Building

```
npm install
npm run package      # fuse-preview-<version>.vsix, to install with 'Install from VSIX...'
npm test             # in a VS Code it downloads; set FUSE_PREVIEW_COMMAND to use a build from source
```
