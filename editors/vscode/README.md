# Fuse Preview for VS Code

Connects VS Code to a running [fuse-preview](https://github.com/fuse-open/fuse-preview):

- In design mode, moving the cursor in a UX file outlines the element it is in,
  in every app connected, and tapping an element in an app opens its UX here.
- UX completes (tags, attributes, values), hover describes tags and attributes,
  and go to definition opens a component's UX or a Fuse type's source, from the
  project's last preview build.
- **Fuse Preview Elements** in the Explorer shows the running app's elements;
  select one to open its UX line and outline it, or **Inspect** it (layout,
  look, and the data its bindings see). **Fuse Preview: Run JavaScript in the
  App** runs code in the app.
- The preview's problems show in the Problems panel: UX that does not compile,
  Uno code that does not build, and what the apps report while they run.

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
