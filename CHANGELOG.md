# Changelog

## Unreleased

### Features

- Preview a project on Windows with `fuse-preview desktop`. Use
  `--headless` for a hidden app with screenshots, input and performance metrics.
  A failed Uno rebuild leaves the previous app running.

### Changes

- Depends on uno exactly 3.0.0-beta.13 (the package bundles uno's compiler) and
  fuselibs 3.0.0-beta.13 or later.

### Fixes

- Detach UX reflection metadata from Uno's compiler after each preview build so
  the compiler IL/AST is garbage-collected instead of keeping hundreds of
  megabytes pinned in the idle `fuse-preview` host process.
- `require("./other")` works in a script loaded with `<JavaScript File="App/Main.js" />`.
  Files were named from the folder above the project, so the preview looked for the module
  in the wrong place and said "module not found", while a normal build found it.
- Report JavaScript and bundle reloads to the dashboard and `wait_for_reload`.
  Verbose logging no longer includes the contents of previous log replies.
- On a busy machine, editors, the MCP server and commands like `highlight` could
  say that a running preview did not answer.

## 1.1.0 (2026-12-03)

### Features

- A dashboard in the browser (press `w`): each connected app's memory, frame rate,
  longest frame and element count over time, with reloads, rebuilds and errors
  marked, and the log. `stats` gives the memory too. Its Elements tab is an
  inspector: the element tree, and the selected element's properties and data; an
  element tapped in design mode is selected there, and one selected there is
  outlined in the apps.
- The dashboard's Network tab: every request made with Fuse's HTTP client (`fetch`,
  `XMLHttpRequest`, `<Image Url>`...), with status, timing and size, and each one's
  headers and bodies. Needs a uno with `Uno.Net.Http.HttpObserver`.
- The dashboard shows the app's name in its header and tab.
- WebSockets in the Network tab, each with the messages it sent and received. Needs a
  fuselibs with `Fuse.WebSocket.WebSocketObserver`.
- Apps whose uno or fuselibs lack those hooks still preview; the Network tab and the log
  say what cannot be shown.
- The Elements tab's inspector can change an element's properties in the running app, to
  try values out: lists for choices like alignment and true/false, a color picker, a field
  per side for margins, padding and corners, and a unit for sizes. Changes last until the
  app reloads, and colors show as UX writes them (`#22aa66`). Buttons and text inputs
  show their text in the tree, and icon-font glyphs show as "icon U+EDFC".
- The inspector shows an element's size, place, margin and padding as a box model, as a
  browser's inspector does; clicking a margin or padding edits it.
- What was changed in the inspector can be saved to the element's tag in its UX file
  (**Save to** `file.ux:line`), keeping the rest of the file as it is, or undone in the
  app. Values set by bindings are left to the file. On a line with several tags, the
  element's own tag is changed.
- `fuse-preview mcp`: a Model Context Protocol server for AI agents, with tools to
  take screenshots, read the element tree, inspect elements, tap and long-press,
  swipe, scroll, type into a TextInput, run JavaScript, read the log and the
  project's problems, measure the frame rate, and turn the debugging aids on and
  off. Elements are named by the text they show, their `ux:Name`, their path in the
  tree, their UX file and line, or the number `get_element_tree` and marked
  screenshots give them. Actions answer once the app has settled; `wait` waits for an
  element to show or go.
- More MCP tools: `set_property` tries a value out in the running app, `wait_for_reload`
  waits after saving files until the app runs them and says whether the UX or build
  failed, and `get_network` lists the requests and WebSockets the app made, or one in
  full.
- `tree --json` gives each element's place in the app (`x`, `y`, in points).
- The MCP names something to tap by the words inside it rather than an icon-font glyph
  before them, and shows a glyph alone as `icon U+E8B6`.

### Fixes

- Design mode outlines only the element selected, in the dashboard or by a tap, not
  everything its UX line made (each item of an `Each`, or the same element on a page kept
  behind). The outline stays after the app reloads or restarts, after design mode is
  turned off and on, and when an editor's language server highlights the element's line.

## 1.0.0 (2026-11-28)

First release of fuse-preview as a standalone tool, ported from the preview in
fuse X Studio.

### Features

- `fuse-preview android|android-emu|ios|ios-sim [project]` builds a preview
  app, installs it and updates it live as `.ux`, JavaScript and bundle files change.
- Several targets at once: `fuse-preview android-emu ios-sim` builds each in
  turn and updates all apps on every save. `--device <target>=<id>` picks a
  device per target.
- Runs natively on Apple Silicon, including the arm64 iOS simulator.
- Runs on Windows and Linux for the `android` and `android-emu` targets. The
  Android SDK and JDK are found in Android Studio's default locations on each
  system, and the iOS targets say clearly that they need a Mac. The package
  ships the Windows builds of the .NET libraries uno uses, which the build needs
  there.
- Runs on .NET 10 or later (built for .NET 10, the current LTS; .NET 6 and 8 are out of support).
- A new npm launcher: it finds `dotnet` (on `PATH`, in `$DOTNET_ROOT` or the
  usual install folders) and says how to install .NET when it is missing,
  passes on fuse-preview's exit code (also when it is killed by a signal), and
  forwards SIGTERM and SIGHUP so fuse-preview never outlives it. It replaces
  `dotnet-run`, whose installer installed a .NET that fuse-preview could not
  use and never started fuse-preview afterwards.
- Finds the `.unoproj` in the current folder or a parent folder.
- `--build-only` builds every target and exits, for scripts and CI.
- `--version` shows the fuse-preview version and the bundled uno version, and
  fuse-preview warns when the app uses a different uno version.
- Terminal keys while previewing: `r` restarts every app from a clean state,
  `m` opens the developer menu in every app.
- A clearer developer menu (three-finger hold, or `m`) with Restart app and a
  Back button for iPhones.
- `-D<NAME>` passes defines to the preview build, e.g.
  `-DENABLE_IMPLICIT_GRAPHICSVIEW` to preview with OpenGL rendering like the app.
- Errors show in the app and the terminal: UX that does not compile (with
  file and line), exceptions and JavaScript errors that stop the app (with
  where they happened, and Restart app), and errors the app reports while
  running. Saving a fix recovers without reconnecting.
- `console.warn` and `console.error` lines start with `Warning: ` and `Error: `, and
  errors are printed to stderr.
- Apps only connect from this machine (simulators, and Android over
  `adb reverse`) unless the `ios` target or `--lan` needs the network, and must
  present a per-project token built into them. An app built by a different
  fuse-preview version is told to reinstall instead of failing in odd ways.
- `--tablet` previews on an iPad simulator or a tablet emulator, creating a
  tablet AVD from an existing system image when there is none.
- Code changes (`.uno`, native code, the `.unoproj`) rebuild and reinstall the
  app in the background while it keeps running; `--no-rebuild` and `b` leave
  that to you.
- Design mode (`d`, or `fuse-preview design on|off`): tap an element to find
  its UX line, and `fuse-preview highlight file.ux:line` outlines what a line
  made, in every app.
- `fuse-preview lsp`, a language server with extensions for VS Code and Zed:
  highlights follow the cursor, tapped elements open in the editor, and UX gets
  completion, hover, go to definition and problems.
- Look inside the running app: `tree`, `inspect`, `js` (a JavaScript console)
  and `stats`, plus debugging aids for layout bounds, a frame rate counter, a
  trigger log and a network log. All of it is also in the developer menu,
  which opens by shaking the device or the emulator's menu key.
- TypeScript (`.ts` files, `<TypeScript>`) is transpiled with source maps, and
  on iOS Safari's Web Inspector sets breakpoints in the app's JavaScript.
- `--qr` connects an installed preview app again over the network by scanning
  a QR code, without a cable or a new install.
- Published as the npm package `@fuse-open/fuse-preview`; uno and fuselibs come
  from the app's `node_modules`.

### Fixes compared to fuse X Studio

- Taps and scrolling reach the previewed app on iOS and Android.
- Bundle files (images, fonts) are synced to the app when they change.
- A failed build no longer launches a stale app.
- UX compile errors and app diagnostics are printed without `-v`, and an
  exception is printed once with its real type.
- The preview app is named after the project ("sticky-headers (preview)")
  instead of " (preview)" when the `.unoproj` has no `Title`, and an
  `Android.ApplicationLabel` or `iOS.BundleName` set by the project gets the
  " (preview)" mark too.
- The preview app's icon is the app's own icon with a play badge, or the Fuse
  preview icon if the app has none. On iOS the preview icon never applied
  (uno did not find the icon properties as they were spelled), so previews
  showed the default Fuse icon.
- When the emulator quits at start (e.g. without enough disk space),
  fuse-preview says so at once instead of waiting three minutes, and a phone
  emulator that is already running is no longer taken for the one it started.
- The connection dialogs show their whole message on iOS, and an exception
  without a stack trace no longer breaks sending it.
- Clear errors for a busy port, unknown options and missing option values.
