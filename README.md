# fuse-preview

Live preview for Fuse apps. fuse-preview builds your app, installs it on an
Android or iOS device, emulator or simulator, and updates it as you edit: save a
`.ux` file and the running app changes in about a second.

<p align="center">
  <img src="docs/images/live-reload.gif" alt="Editing MainView.ux: each save changes the running app at once" width="800">
</p>

Around that it gives you what you need to build the app: a dashboard in the browser
with an element inspector, the app's network requests and its performance; a design
mode that takes you from what you see to the line that made it; an editor extension;
and an [MCP](https://modelcontextprotocol.io) server, so an AI agent can see and drive
the app while it edits it.

It is the live preview from fuse X Studio as a command line tool; Studio is not
needed. It runs on macOS (Android and iOS, natively on Apple Silicon), Windows
and Linux (Android).

```
cd my-app                        # the folder with your .unoproj
npm install --save-dev @fuse-open/uno@beta @fuse-open/fuselibs@beta @fuse-open/fuse-preview
npx fuse-preview android-emu     # or: android; on a Mac also ios-sim, ios
```

## What it does

### Live reload

Save a `.ux`, JavaScript or TypeScript file and the app updates in place, on every
device you preview on at once. Change `.uno` or native code and the app is rebuilt and
reinstalled in the background while it keeps running. A mistake shows in the app and
the terminal with its file and line, and the app keeps running the last UX that
worked. [More](#while-it-runs)

### Design mode: from the screen to the source

Press `d` and tap anything in the app: it is outlined with its type and size, the
terminal names its line (`Tapped MainView.ux:47 (DockPanel)`), the dashboard selects
it, and an editor with the extension opens it. It works the other way too: move the
cursor in the editor, or select an element in the dashboard, and the app outlines it.
[More](#design-mode-and-highlighting)

<p align="center">
  <img src="docs/images/design-mode.png" alt="Design mode outlining a menu card with its type and size" width="300">
</p>

The [language server](#working-from-an-editor) adds completion, hover, go to definition
and live problems for `.ux` files, in VS Code, Zed and other editors.

### Dashboard

Press `w` to open it in the browser.

**Elements** is an inspector, as in a browser: the app's element tree, and for the
element selected its box model, its properties and the data its bindings see. Change a
property to try a value out and the app shows it at once; **Save to** writes it into the
element's tag in its UX file. [More](#dashboard-1)

<p align="center">
  <img src="docs/images/dashboard-elements.png" alt="The Elements tab: the element tree, and a menu card's box model and properties, with its padding changed and ready to save" width="900">
</p>

**Network** lists the requests the app makes: `fetch`, `XMLHttpRequest`, images and
WebSockets, with their headers, bodies and messages. It needs a uno and fuselibs with
the hooks for them; with older ones the app still previews. [More](#dashboard-1)

<p align="center">
  <img src="docs/images/dashboard-network.png" alt="The Network tab: the menu's JSON and its images, with the JSON response laid out" width="900">
</p>

**Performance** charts each app's memory, frame rate, longest frame and element count
over time, with reloads and errors marked, so you can see what a change costs.

<p align="center">
  <img src="docs/images/dashboard-performance.png" alt="The Performance tab: memory, frame rate, longest frame and element count over five minutes" width="900">
</p>

### AI agents

`fuse-preview mcp` lets an AI coding agent such as Claude Code work on the app the way
you do: it saves a change, waits until the app runs it or reads the errors, looks at
the screen, taps through the app, and checks the requests and the log. Its screenshots
number what can be tapped, and elements are named by the text they show:

```
wait_for_reload  → The UX did not compile:
                     MainView.ux:22: error: Could not resolve type 'Txt'
wait_for_reload  → Reloaded and settled.
tap "Tea"        → Tapped Panel MainView.ux:30 at 134.8,188.2 (settled after 0.1 s)
get_network      → [1/551459-9] GET 200 OK  22 ms  536 B  http://127.0.0.1:8099/menu.json
set_property     → FontSize of Text (MainView.ux:24) is now 32 in the app, until it
                   reloads; it is 354×38.3 at 24,122. To keep it, write FontSize="..."
                   on the tag at MainView.ux:24.
```

<p align="center">
  <img src="docs/images/mcp-marks.png" alt="A screenshot as an agent gets it, with a numbered box on each element it can act on" width="300">
</p>

Taps, swipes and typing go through Fuse itself, so it needs no other tools such as idb,
adb or Maestro. [More](#ai-agents-mcp)

### And more

- **Several devices at once**: `fuse-preview android-emu ios-sim` updates both on every save.
- **Developer menu** in the app (shake, or `m`): restart, the element tree, a JavaScript
  console and debugging aids, with no second terminal.
- **Commands** to look inside the running app: `tree`, `inspect`, `js`, `stats`.
- **Breakpoints** in JavaScript and TypeScript on iOS, with Safari's Web Inspector.
- **Installed apps** connect by QR code, also over Wi-Fi.

The screenshots are of [docs/demo](docs/demo), a small app you can preview yourself.

---

## Using fuse-preview

### Requirements

|                    | macOS                                   | Windows 10/11 (x64)   | Linux (x64)           |
|--------------------|-----------------------------------------|-----------------------|-----------------------|
| Targets            | `android`, `android-emu`, `ios`, `ios-sim` | `android`, `android-emu` | `android`, `android-emu` |
| Node.js 18+ with npm | yes                                   | yes                   | yes                   |
| .NET runtime 10+   | `brew install dotnet` or the [installer](https://dotnet.microsoft.com/download) | `winget install Microsoft.DotNet.Runtime.10` | `sudo apt-get install -y dotnet-runtime-10.0`, `sudo dnf install dotnet-runtime-10.0`, or [without root](#installing-net-without-root) |
| Android emulator   | nothing more                            | Windows Hypervisor Platform, or the Android Emulator hypervisor driver | a usable `/dev/kvm`: `sudo usermod -aG kvm $USER`, then log in again |
| Android device (USB) | nothing more                          | the phone maker's USB driver, if `adb devices` does not list it | udev rules (`sudo apt-get install android-sdk-platform-tools-common`) and the `plugdev` group |
| iOS                | Xcode                                   | not supported         | not supported         |

**Android.** Install [Android Studio](https://developer.android.com/studio), and
in its SDK Manager:

- *Android SDK Platform-Tools*, *Android Emulator*, and a system image and AVD
  for `android-emu`;
- an *Android SDK Platform* and *Android SDK Build-Tools*;
- *NDK (Side by side)*, the version uno asks for (currently 30.0.16248370; set
  `android.ndk.version` in `.unoconfig` to override);
- *CMake*.

The build needs JDK 17 or later; Android Studio's bundled JDK is found by itself.
The command-line tools and any JDK 17+ work too.

fuse-preview does not install .NET; if `dotnet` is missing, it says how to get it.

#### Installing .NET without root

```
curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0 --runtime dotnet
export DOTNET_ROOT=$HOME/.dotnet PATH=$PATH:$HOME/.dotnet   # add to your shell profile
```

When `dotnet` is not on `PATH`, fuse-preview also looks in `$DOTNET_ROOT`,
`~/.dotnet` and `/usr/share/dotnet`.

### Install

Install it in your app with uno and fuselibs, as above, and run `npx fuse-preview`.
fuse-preview needs uno 3.0.0-beta.13 and fuselibs 3.0.0-beta.12 or later, which
npm has under the `beta` tag; without `@beta`, npm installs Fuse 2.
A global install (`npm install -g @fuse-open/fuse-preview`) works too; uno and
fuselibs still come from the app's `node_modules`. No other setup is needed.

### Run

```
fuse-preview <target>... [project] [options]
```

| Target        | Previews on                                                         |
|---------------|---------------------------------------------------------------------|
| `android`     | the connected Android device, or the only running emulator          |
| `android-emu` | an Android emulator; starts the first AVD if none is running        |
| `ios`         | an iOS device on USB (needs `--device <udid>`, see [iOS devices](#ios-devices)) |
| `ios-sim`     | the booted iOS simulator; boots the first iPhone simulator if none is |

Give several targets to preview on all of them at once, e.g.
`fuse-preview android ios-sim`; every save updates all of them.

`project` is a `.unoproj` or its folder. Without it, fuse-preview looks in the
current folder and then its parents, so you can run it from anywhere in the app.

| Option                    | Effect                                                         |
|---------------------------|----------------------------------------------------------------|
| `--device <id>`           | use this device or simulator (adb serial, UDID or name)        |
| `--device <target>=<id>`  | the same for one of several targets, e.g. `--device ios=<udid>` |
| `--avd <name>`            | the emulator `android-emu` starts                              |
| `--tablet`                | use an iPad simulator, or a tablet emulator (created if none exists) |
| `--port <n>`              | use ports n and n+1 (default 12124 and 12125)                  |
| `--lan`                   | let apps connect over the network, e.g. an Android device on Wi-Fi |
| `--qr`, `--qr-invert`     | connect an already installed app by [QR code](#connecting-an-installed-app-with-a-qr-code) |
| `--no-launch`             | build and serve the preview, but do not install the app        |
| `--no-rebuild`            | do not rebuild the app when its code changes; press `b` instead |
| `--build-only`            | build every target, then exit (non-zero if a build failed)     |
| `-D<NAME>`                | build with a define, as `uno build -D` does                    |
| `-v`, `--verbose`         | show tool commands, messages between host and app, and stack traces |
| `--version`, `-h`         | show the version, or help                                      |

The preview app is installed as *Name (preview)*, with the app's icon and a play
badge. Stop fuse-preview with Ctrl+C.

- **Security.** fuse-preview only accepts connections from this machine
  (Android reaches it through `adb reverse`), unless `ios`, `--lan` or `--qr`
  needs the network. Apps must present a token built into the preview app
  (`build/preview/.token`), so other programs cannot fetch your project.
- **Windows.** Use Windows Terminal, PowerShell or Command Prompt. In Git Bash,
  start it with `winpty fuse-preview`, or Ctrl+C and the keys do not work. After
  Ctrl+C, wait a moment before closing the window. With `--lan`, allow `dotnet`
  through the firewall on private networks.
- **OpenGL rendering.** The preview renders with native views, as fuselibs 3
  apps do. For an app built with `-DENABLE_IMPLICIT_GRAPHICSVIEW`, pass the same
  define.

### While it runs

| Key | Does                                                                 |
|-----|----------------------------------------------------------------------|
| `r` | restart every app from a clean state, without rebuilding             |
| `b` | rebuild and reinstall the app                                        |
| `m` | open the developer menu in every app                                 |
| `d` | turn [design mode](#design-mode-and-highlighting) on or off          |
| `l`, `p`, `t`, `n` | toggle layout bounds, frame rate counter, trigger log, network log ([debugging aids](#debugging-aids)) |
| `w` | open the [dashboard](#dashboard) in the browser                      |
| `h` | show these keys                                                      |

**What updates live:**

| You change                                       | What happens                          |
|--------------------------------------------------|---------------------------------------|
| `.ux` files                                      | the app updates in place              |
| JavaScript, TypeScript, images, fonts and other bundle files | the file is sent to the app |
| `.uno`, native code (`.java`, `.kt`, `.m`, `.swift`, `.cpp`, ...) or the `.unoproj` | the app is rebuilt in the background and reinstalled |

During a rebuild (about 15-30 s for a small change) the app keeps running and
shows *Rebuilding the app*. UX saved meanwhile loads once the new app starts. If
the code does not build, the errors show in the app and the next save tries again.

**Errors** show in the app and the terminal. UX that does not compile shows its
file and line (`MainView.ux:3: error: ...`), and the app keeps running the last UX
that compiled. An exception or JavaScript error that stops the app shows where it
happened; save a file or tap **Restart app** to go on. **Dismiss** hides an error
until the next one.

### Developer menu

The developer menu puts every debugging feature in the app, so you need no
second terminal. Open it with `m`, by shaking the device (**Device > Shake** or
Ctrl+Cmd+Z in the iOS simulator), the menu key (Cmd+M or Ctrl+M in the Android
emulator), or a three-finger hold. It has:

- **Restart app**, and **Back button** (a hardware back press, for iPhones);
- switches for design mode and the [debugging aids](#debugging-aids), for every
  connected app;
- **Elements**: browse the element tree, with each element's properties and the
  data its bindings see;
- **JavaScript console**: run JavaScript in the app;
- **Measure performance**: frame rate and frame times over two seconds.

### Design mode and highlighting

Design mode finds which UX made what you see. Turn it on with `d`, the developer
menu, or `fuse-preview design on|off`. The apps then stop taking touches (they
keep animating) and show a banner. Tap an element to find its UX: every app
outlines it, the terminal prints `Tapped MyCard.ux:4 (Rectangle)`, and an editor
with the [language server](#working-from-an-editor) opens that line. The smallest
element under your finger wins.

The other way round, point at a line and the apps outline every element made
from it, with its type and size:

```
fuse-preview highlight MainView.ux:12          # file:line:column works too
fuse-preview highlight Pages/Home.ux:30 app    # with the project, like other commands
fuse-preview highlight --clear
```

- An element used many times (a `ux:Class`, `Each` items) gets an outline for
  each instance on screen. A trigger or action outlines the element it is in.
- Lines are those of the UX the apps last received, so save before highlighting.
- Native views inside a `NativeViewHost` draw above the outlines.

These commands, like the ones below, reach the preview running for the project
through `build/preview/.host`, on this machine only. They exit non-zero if no
preview is running.

### Working from an editor

`fuse-preview lsp` is a language server for `.ux` files that connects to the
running preview (and picks up one started later). It gives:

- **Highlighting from the cursor**: in design mode, the element under the cursor
  is outlined in the apps, even with unsaved edits.
- **Tapped elements open** at their line in the editor.
- **Completion, hover and go to definition**: tags, attributes, enum values and
  closing tags, from the types of the last preview build
  (`build/preview/ux-catalog.json`).
- **Problems**: UX that does not compile, Uno code that does not build, and
  errors the apps report while running, such as a broken binding.

**VS Code.** Build the extension in `editors/vscode` (`npm install && npm run
package`) and install the `.vsix` with *Extensions: Install from VSIX...*. It adds
*Fuse Preview: Start Preview*, *Design Mode On/Off*, *Run JavaScript in the App*,
and an **Elements** view in the Explorer. For a build from source, set
`fusePreview.command` to e.g. `["dotnet", "/path/to/fuse-preview.dll"]`.

**Zed.** Map `.ux` to XML (`"file_types": { "XML": ["ux"] }`) and install
`editors/zed` with *zed: install dev extension* (needs Rust via rustup on Zed's
`PATH`). Zed asks only the first XML server for highlights, so put fuse-preview
first. To run a build from source, set its binary:

```json
"languages": { "XML": { "language_servers": ["fuse-preview", "..."] } },
"lsp": { "fuse-preview": { "binary": { "path": "/usr/local/share/dotnet/dotnet", "arguments": ["/path/to/fuse-preview.dll", "lsp"] } } }
```

**Other editors.** Run `fuse-preview lsp` over stdin/stdout for `.ux` files; the
editor should request document highlights when the cursor moves.

### Looking inside the running app

From another terminal (or the developer menu), ask the first connected app about
itself:

```
fuse-preview tree [--all]            # its elements, with size, UX line and place, e.g. [1/0/2]
fuse-preview inspect 1/0/2           # one element: layout, look, and the data its bindings see
fuse-preview inspect MainView.ux:12  # or the first element made from a line
fuse-preview js "count.value"        # run JavaScript in the global scope; require() works
fuse-preview js                      # an interactive prompt
fuse-preview stats                   # frame rate, frame times and element count over 2 s
```

`--json` prints `tree` and `inspect` as JSON. To reach a module's data from `js`,
`require()` its file or inspect an element.

#### Debugging aids

Each is turned on and off with a key, the developer menu, or a command, and stays
on for apps that connect later:

| Key | Command | What the apps do |
| --- | --- | --- |
| `l` | `fuse-preview bounds on\|off` | outline every element, colored by depth |
| `p` | `fuse-preview perf on\|off` | show a frame rate counter |
| `t` | `fuse-preview triggers on\|off` | print triggers as they turn on and off, with their UX line |
| `n` | `fuse-preview network on\|off` | print each `fetch`/`XMLHttpRequest`: method, URL, status and time |

### Dashboard

While a preview runs, `http://127.0.0.1:<port + 2>/` (printed at the start, e.g.
`http://127.0.0.1:12126/`; press `w` to open it) charts each connected app over the
last 1 to 15 minutes: its memory (the footprint on iOS, as Xcode's gauge shows it;
the resident memory on Android), frame rate, longest frame, and element count. Reloads,
rebuilds, errors and apps connecting are marked on the charts, and the log is below,
with the build output hidden unless you ask for it.

Use it to see what a change costs: memory that climbs each time a page opens and does
not come back, an element count that only grows, or a stutter (a frame over 33 ms)
when something animates. The apps measure only while the page is open. It serves this
machine only. `fuse-preview stats` gives the memory too.

The **Elements** tab is an inspector, as in a browser: an app's element tree, and for
the element selected its size, its properties, and the data its bindings see. Turn
design mode on (there, with `d`, or from the app's menu) and tap an element in the app:
the tab opens with it selected. Select one in the tree, or move with the arrow keys, and
the apps outline it; **Open in editor** shows its line in your editor.

Its properties can be changed there to try values out: sizes, margins, alignment, colors,
text and more, each with an editor that suits it, and the app shows the change at once.
**Save to** writes the changes into the element's tag in its UX file (only that tag
changes, and an `auto` size removes the attribute), and the app reloads with them; **Undo**
sets them back in the app. A value set by a binding (`Value="{title}"`) or text written
between the tags is left to you, with a message saying so. A component's inner element
is saved in the component's file, so it changes every use of it.

The **Network** tab lists the requests the apps make with Fuse's HTTP client while the
page is open: the JavaScript's `fetch` and `XMLHttpRequest`, and what Fuse loads
itself, such as an `<Image Url>`. It shows status, method, address, type, size and
time, with a filter and the failed ones on their own, and for each its headers and its
request and response bodies, JSON laid out (bodies are cut at 64 KB). It needs a uno
with `Uno.Net.Http.HttpObserver`, which preview builds only call.

WebSockets (the JavaScript's `WebSocket`) show there too, one row each, with their
**Messages**: what was sent (↑) and received (↓), when and how big, the latest 200 of
them (each cut at 4 KB). A socket opened before the page is listed from its next
message. This needs a fuselibs with `Fuse.WebSocket.WebSocketObserver`.

With an older uno or fuselibs the app still previews: fuse-preview looks for these hooks
in the libraries the app builds with and leaves out what it cannot report, and the tab
and the log say which is missing.

What uses neither does not show: a WebView's own requests (Safari's Web Inspector and
`chrome://inspect` show those), video and map tiles.

### AI agents (MCP)

`fuse-preview mcp [project]` is a [Model Context Protocol](https://modelcontextprotocol.io)
server, so an AI coding agent can see and drive the running app while it edits the
project: look at it, tap it, and check what went wrong after a change. It reaches the
preview as the commands above do, so start the preview first (it may also start later).

| Tool | Does |
| --- | --- |
| `screenshot` | the app as a PNG, one pixel a point; with `marks`, a numbered box on each element to act on |
| `get_element_tree` | what can be acted on (numbered) or read, with label, place and size, and UX file and line; `full` for every node |
| `inspect_element` | one element's layout, look and binding data |
| `set_property` | changes a property in the app to try a value out, until it reloads, and says which tag to write it on |
| `tap` | taps an element (its middle) or a point, as a finger would; `hold_seconds` for a long press |
| `swipe` | drags a finger up, down, left or right, for swipe gestures and pages |
| `scroll` | scrolls a ScrollView a way, or until an element is in view |
| `type_text` | sets a TextInput's value |
| `wait` | until an element shows or goes, e.g. while a page loads, or until the app settles |
| `run_javascript` | runs JavaScript in the app |
| `wait_for_reload` | after saving files, waits until the app runs them: says it reloaded, or gives the UX or build errors |
| `get_network` | the HTTP requests and WebSockets the app made, one line each; one in full, with headers and bodies, by its id |
| `get_log` | what the preview printed since the last call: `console.log`, errors, rebuilds |
| `get_problems` | the project's errors and warnings, by file and line |
| `get_stats` | frame rate and frame times over two seconds |
| `set_debug_aid` | bounds, perf, triggers or network on or off |

Add it to an agent, e.g. Claude Code (`claude mcp add fuse-preview -- npx fuse-preview mcp`)
or any client's MCP settings:

```json
{ "mcpServers": { "fuse-preview": { "command": "npx", "args": ["fuse-preview", "mcp"] } } }
```

Run it in the app's folder, or pass the project. Tools name an element by `mark`, its
number in the last `get_element_tree` or marked screenshot, by `label`, the
text it shows (a Text's value, a Button's text, a TextInput's placeholder), or by
`target`: its `#name` (`ux:Name`), its path in the tree, or the `file:line` of its tag.
When a label matches several elements, the one on screen wins; if more than one is,
the error lists them.

Taps and swipes go through Fuse's pointer events, so `Clicked`, `Tapped`,
`LongPressed`, `WhilePressed`, `SwipeGesture` and `PageControl` respond; native
widgets that take touches themselves (a TextInput's field, a native ScrollView) do
not, hence `type_text` and `scroll`, which set the value and the scroll position.
Taps and swipes need design mode off. Actions answer once nothing on screen has moved
or changed for a few frames (at most 3 seconds), so a screenshot taken next shows what
they did.

### Breakpoints in JavaScript and TypeScript (iOS)

Safari's Web Inspector debugs the app's JavaScript in preview and debug builds:

1. In Safari, turn on **Settings > Advanced > Show features for web developers**.
   On an iPhone, also turn on **Settings > Apps > Safari > Advanced > Web Inspector**.
2. With the app running, choose **Develop > (simulator or iPhone) > Fuse**.
3. In **Sources**, find your files under the project name (inline scripts under
   their UX file), and click a line number or write `debugger;`.

TypeScript is transpiled with source maps, so Safari stops on the lines you
wrote. Android is not supported yet: fuselibs' Android V8 has no debugger.

### iOS devices

List devices with `xcrun devicectl list devices`. Code signing uses
`iOS.DevelopmentTeam` in the `.unoproj`, `ios.developmentTeam` in `.unoconfig`,
or else the first team among your signing certificates.

### Connecting an installed app with a QR code

An installed preview app can connect again without a cable or reinstall, e.g. on
another day or network:

```
fuse-preview android --qr        # or ios
```

This compiles only the UX (seconds), serves the preview on the network and prints
a QR code. Open the app on the same network and tap **Scan QR code**; it remembers
the computer for next time. **Change IP** works too.

- `--qr` implies `--lan` and `--no-launch`, and does not rebuild code.
- `--qr-invert` draws the code white on black, which some scanners cannot read.
- The code only works for its own project.

### Finding Android and iOS tools

| Tool | Looked for in |
|------|---------------|
| Android SDK | `android.sdk.directory` in `.unoconfig`, `$ANDROID_SDK`, `$ANDROID_HOME`, `$ANDROID_SDK_ROOT`, then Android Studio's default (`~/Library/Android/sdk`, `%LOCALAPPDATA%\Android\Sdk`, `~/Android/Sdk`) |
| JDK 17+ | `java.jdk.directory` in `.unoconfig`, `$JAVA_HOME` (if 17+), Android Studio's bundled JDK, then installed JDKs (including `~/.jdks`) |
| Xcode | `$DEVELOPER_DIR`, `xcode-select -p` (if it is an Xcode), then `/Applications/Xcode*.app` |

Set them only if they are not found, in the app's `.unoconfig` or `~/.unoconfig`.
On Windows, quote paths and use forward slashes:

```
android.sdk.directory: "C:/Users/me/AppData/Local/Android/Sdk"
java.jdk.directory: "C:/Program Files/Android/Android Studio/jbr"
```

### Troubleshooting

| Problem | Fix |
|---------|-----|
| The app stays blank or shows an error | Run with `-v` for every message and full stack traces. App output always prints, starting with `App:`. |
| "Port 12124 or 12125 is already in use" | Stop the other fuse-preview or program, or use `--port`. |
| "fuse-preview was built with uno X, but this app uses uno Y" | Install the uno version fuse-preview names. |
| "fuse-preview refused this app" | The app is from another fuse-preview or token (e.g. `build/` was deleted). Run fuse-preview again to reinstall it. |
| Android: the app cannot connect | `adb reverse` is set up on install; if you started the app yourself, run fuse-preview again. |
| Android: the phone is not found | Enable USB debugging and accept the prompt. *unauthorized* means accept it; *no permissions* (Linux) needs udev rules. |
| Linux: the emulator does not start (KVM) | Join the `kvm` group and log in again. In a VM, turn on nested virtualization. |
| "Android Gradle plugin requires Java 17" | Install a JDK 17+ (or Android Studio), or set `java.jdk.directory`. |
| Windows: Android build fails with é or ü in a path | The project, SDK and JDK must have ASCII-only paths (e.g. `C:\dev\MyApp`, `C:\Android\Sdk`); point `ANDROID_HOME`/`JAVA_HOME` there. |
| Windows: "running scripts is disabled" from `npx` | Use `npx.cmd fuse-preview`, or `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned`. |
| "You must install or update .NET" | Install .NET 10 or later. |
| iOS simulator: "has x86_64 code, but this Mac's simulators run arm64" | Use uno 3.0.0-beta.13 and fuselibs 3.0.0-beta.12 or later, which build for the arm64 simulator. |

---

## Working on fuse-preview

### Building from source

Put uno, fuselibs and fuse-preview checkouts side by side (`Fuse/uno`,
`Fuse/fuselibs`, `Fuse/fuse-preview`), then:

Until the uno and fuselibs changes fuse-preview needs are merged, their `master`
branches are not enough; [#1](https://github.com/fuse-open/fuse-preview/issues/1)
lists the pull requests.

1. **Tools.** The .NET 10 SDK (see `global.json`), the Android tools, and Xcode on
   macOS. Without root, use
   `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 10.0` and
   put `~/.dotnet` first on `PATH`. On Windows, run the scripts from Git Bash.
2. **uno.** `make` in `uno/` (or `bash scripts/build.sh`).
3. **fuselibs.** `npm install && npm run build` in `fuselibs/`, once.
4. **Uno runtime assemblies.** `bash scripts/update-uno-runtime.sh` fills
   `external/uno/` with the Uno libraries compiled for .NET, which fuse-preview
   compiles against.
5. **fuse-preview.** `dotnet build src/FusePreview.Cli`. The program is
   `src/FusePreview.Cli/bin/Debug/net10.0/fuse-preview`. If uno is not at `../uno`,
   add `-p:UnoRoot=/path/to/uno`.
6. **Apple Silicon iOS simulator.** Until uno uses an `uno-base-iOS-static`
   package with arm64 simulator libraries
   ([fuse-open/legacy-cpp-framework#8](https://github.com/fuse-open/legacy-cpp-framework/pull/8)),
   run `make ios` in a [legacy-cpp-framework](https://github.com/fuse-open/legacy-cpp-framework)
   (uno-base) checkout, and copy its `lib/Debug-iphonesimulator` and
   `lib/Release-iphonesimulator` folders over those in
   `uno/lib/build/UnoCore/prebuilt/iOS/lib` (after the first iOS build has made it).

**After updating uno**, rebuild uno, rerun `update-uno-runtime.sh`, and rebuild
fuse-preview. fuse-preview carries its own copy of uno's compiler, and a stale
copy builds with a different uno than the libraries.

Try changes with `fuse-preview ios-sim testapp` (or `android`).

### Tests and CI

```
npm test                                            # or: dotnet test fuse-preview.sln
fuse-preview android ios-sim testapp --build-only   # checks that preview apps still build
```

`.github/workflows/ci.yml` builds everything and runs the tests on macOS, Linux and
Windows, and packs the npm package. The `smoke` job (test app builds) is off
until `SMOKE_BUILDS` is `true`.

### Configuration (`.unoconfig`)

The checkout's `.unoconfig` points at `../uno` and `../fuselibs`, so apps need
none of their own. If your checkouts are elsewhere, give the app one
(`testapp/unoconfig.example` is a template):

```
searchPaths.sources += /path/to/uno/lib
searchPaths.sources += /path/to/fuselibs/Source
searchPaths.sources += /path/to/fuse-preview/packages
uno.command: /path/to/uno/bin/uno
```

### How it works

```
fuse-preview ──► proxy (port)       ◄── the app asks where the host is
             └─► host  (port + 1)   ◄── the app says hello, then receives bytecode
```

1. **Build.** The host builds a preview version of the app with uno, adding the
   preview client (`Fuse.Preview.Core`) and replacing the main class, so the app
   starts empty and connects back.
2. **Install.** fuse-preview installs and starts it (`adb`, `simctl`, `devicectl`).
3. **Run.** The host compiles the UX to bytecode and sends it; the app runs it in
   a small virtual machine, which is why updates are fast.
4. **Update.** On each change the host sends new bytecode or the changed file.

**Protocol.** The first message on a connection is `Hello`, with the protocol
version, the token and a role. Apps get the UX. Control tools (`highlight`,
`design`, editors) connect from this machine only. The host answers their hello
with a `DebugLog` "connected" or an `Error`, then answers each message with a
`DebugLog` or an `Error`. After `PreviewCommand` "subscribe", they get only
events (`PreviewEvents`: `ProjectIssues`, `SourceShown`). Raise
`Hello.CurrentProtocol` when old apps and hosts would no longer understand each
other.

### Project layout

```
src/FusePreview.Cli/            the fuse-preview command
  Program, CommandLine            options, and the control commands (highlight, design...)
  AppViews                        tree, inspect, js and stats
  LanguageServer/                 the language server for editors
src/FusePreview.Host/           the host
  PreviewRunner                   starts the proxy, host and dashboard; terminal keys
  Server/                         accepts apps (SimulatorServer, AppSession), the proxy,
                                  ports and addresses, the files sent to apps
  Control/                        what control tools send and get back, editor events
  Build/                          builds each target (TargetBuilds, UnoBuild), rebuilds
                                  when code changes, the uno version check, transpiling
  Project/                        the preview's project: app class, icon, watched files
  Ux/                             compiles UX to bytecode; UX types, completion, hover
  Launch/                         installing and starting the app (Android, iOS)
  Dashboard/                      the dashboard page and what it serves
  Terminal/                       what the terminal prints: the log, app output, QR code
src/FusePreview.Simulator/      the UX compiler: parser, UXIL, code generation
src/FusePreview.Core/           the host side of the code shared with the app
src/FusePreview.Tests/          unit tests, in the folders of what they test
packages/Fuse.Preview.Core/     the preview client inside the app (Uno)
  Application, ApplicationStates  the app's states: connecting, loading, running
  Connection/                     reaching the host: client, proxy, QR code, last address
  Tools/                          answers to the control tools and agents, debugging aids,
                                  metrics
  UI/                             developer menu, overlays, dialogs
  Platform/                       device info, shake, reflection
  iOS/                            Objective-C for the QR scanner and shake
packages/Outracks.Simulator/    bytecode, messages and the virtual machine (shared)
editors/                        the VS Code and Zed extensions
bin/, lib/run.js                the npm launcher, which finds dotnet
scripts/                        runtime and packaging scripts
testapp/                        a small app for trying changes
```

Folders group files by what they do; namespaces are unchanged (`Fuse.Preview` for the
host, `Outracks.Simulator.Client` for the app).

### Code shared between host and app

The host writes bytecode and messages and the app reads them, so both compile the
same files in `packages/Outracks.Simulator` (`Bytecode/`, `Messages/`, most of
`Runtime/` and `Common/`). They must compile as both C# and Uno:

- **No `#if`**: Uno compiles both branches.
- **No Uno-only syntax** (`debug_log`, `extern(...)`); use `Uno.Diagnostics.Log.Debug`.
- **Do not write `Uno.List` and the like**: import the Uno namespaces and write
  `List`, `Stream`; the host's global usings map them to .NET types.

Building fuse-preview checks the C# side; previewing an app checks the Uno side.

Two files have a device copy in `packages/Outracks.Simulator/Common` and a host
copy in `src/FusePreview.Core`; change both together: `BinaryMessage.cs` (the wire
format; the device uses Uno streams) and `Optionals/Optional.cs`. `Tasks.cs`,
`Closure.cs` and `MissingStuff.cs` are device only.

### Debugging

- `-v` prints debug output. Running the host without the CLI, set
  `FUSE_PREVIEW_DEBUG=1`, or `FUSE_PREVIEW_TRACE=1` for stack traces only.
- `--no-launch` lets you start the app yourself or attach a debugger. On Android,
  also run `adb reverse tcp:12124 tcp:12124` and the same for 12125.
- The generated preview project is in `<app>/build/preview/previewhost`.
- **Build errors after updating uno**, or libraries rebuilding on every run:
  rebuild fuse-preview, so its copy of uno's compiler matches.
- **macOS `Killed: 9` on start**: in the output folder, run
  `cp fuse-preview fuse-preview.tmp && mv fuse-preview.tmp fuse-preview`.

### Packaging for npm

`npm pack` and `npm publish` run `scripts/pack.sh` first (bash; on Windows use Git
Bash, then `npm pack --ignore-scripts`). It builds:

- `bin/`: fuse-preview in Release for every system, the launcher, and a
  `.unoconfig` that points uno at the preview packages;
- `packages/build/`: Release builds of the preview packages, with their sources.

It uses `uno` from `PATH` or `../uno/bin/uno` (override with `UNO`). The package
brings its own uno compiler and uses the app's `@fuse-open/uno` for the standard
library, so keep them at the same version. uno and fuselibs are optional peer
dependencies, so apps using checkouts don't get conflicting npm copies.

## License

MIT, see [LICENSE.txt](LICENSE.txt). Derived from the preview in
[fuse X Studio](https://github.com/fuse-open/fuse-studio). Uses
[ImageSharp](https://github.com/SixLabors/ImageSharp) 2.1 (Apache-2.0) to draw the
preview icon.
