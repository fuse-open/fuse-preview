# Cafe: the demo app

The app in fuse-preview's README screenshots: a café menu that loads its items and
images with `fetch` from a small local server, so the dashboard's Network tab has
requests to show.

```
cd docs/demo
python3 -m http.server 8099 -d server &     # the menu and its images
npx fuse-preview ios-sim                     # or android-emu
```

On the Android emulator the app reaches this machine as `10.0.2.2`: change `server`
at the top of `Cafe.js`.

Things to try:

- Edit `MainView.ux` (a title, a color, a corner radius) and save.
- Press `d`, tap a card, and see it selected in the dashboard (`w`).
- In the dashboard's Elements tab, change a card's padding, then **Save to** the file.
- Add drinks with **+** and watch the Network and Performance tabs.
- Connect an agent: `claude mcp add fuse-preview -- npx fuse-preview mcp`.

The images in `server/img` were drawn for this demo.
