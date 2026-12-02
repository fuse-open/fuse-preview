# The dashboard page

`Dashboard.cs` serves these files from the host's resources: `index.html` at `/`, and the
others at their path (`/css/base.css`, `/js/main.js`). The page is plain HTML, CSS and
JavaScript modules, with no build step; an edit shows after `dotnet build` and a restart.

| File | What it does |
|---|---|
| `index.html` | The header, tabs and each tab's empty sections. |
| `css/base.css` | Colors (light and dark), and what the tabs share: header, toolbars, panes, tables. |
| `css/details.css` | The right pane of Elements and Network. |
| `css/performance.css`, `elements.css`, `network.css`, `log.css` | Each tab's own look. |
| `js/main.js` | Polls `/data`, switches tabs and wires the header's controls. |
| `js/state.js` | What the page knows of the apps, shared by the tabs. |
| `js/dom.js` | Helpers for making elements and talking to the host (`getJson`, `post`). |
| `js/performance.js` | Tiles, charts and the table of samples. |
| `js/elements.js` | The element tree, design mode, selecting an element. |
| `js/inspector.js` | The selected element's properties by section, its data, and saving changes to its UX file (`/save`, `Ux/UxAttributes.cs`). |
| `js/editors.js` | An editor for each kind of property. |
| `js/network.js` | Requests and WebSockets, and the one selected. |
| `js/log.js` | The log. |

To add a tab: a `<button role="tab">` and a `<section>` in `index.html`, a module for it,
and a call from `showTab` in `main.js` if it fetches while open. To let the inspector
change another property: its setter in `packages/Fuse.Preview.Core/Tools/AppEdits.uno`,
and, if a plain field does not suit it, an entry in `editors.js`.
