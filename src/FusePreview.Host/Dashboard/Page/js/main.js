// The dashboard: polls /data each second for what came since the last answer, and shows it
// in the tab open. The host turns the apps' measuring on while this page asks, and off a
// little after it stops.

import { $, getJson } from "./dom.js";
import { state, KEEP } from "./state.js";
import { appendLog } from "./log.js";
import { renderPerformance } from "./performance.js";
import { tree, setDesign, renderAppChoice, loadTree, reveal } from "./elements.js";
import { pollNetwork } from "./network.js";

async function poll() {
	try {
		merge(await getJson(`/data?since=${state.since}&log=${state.log}`));
		setStatus(true);
	} catch (e) {
		setStatus(false);
	} finally {
		setTimeout(poll, 1000);
	}
}

function merge(data) {
	setTitle(data.title);
	state.now = data.now;
	setDesign(data.design);
	// A tap in design mode: find it in the tree. One from before the page opened only shows
	// if the Elements tab is open; a new one opens it.
	if (data.selected && (!state.selected || data.selected.n !== state.selected.n)) {
		state.selected = data.selected;
		if (!state.first || state.tab === "elements")
			reveal(data.selected);
	}
	if (data.events.some(e => e[1] === "reload") && !state.first && state.tab === "elements")
		loadTree(true);
	state.first = false;
	state.since = data.now;
	for (const a of data.apps) {
		let app = state.apps.get(a.id);
		if (!app) {
			app = { id: a.id, slot: state.apps.size, samples: [] };
			state.apps.set(a.id, app);
		}
		app.device = a.device || "App " + a.id;
		app.connected = a.connected;
		app.samples.push(...a.samples);
		if (app.samples.length > KEEP)
			app.samples.splice(0, app.samples.length - KEEP);
	}
	state.events.push(...data.events.map(([t, kind, text]) => ({ t, kind, text })));
	state.events = state.events.filter(e => e.t > state.now - KEEP);
	state.log = data.log.next;
	appendLog(data.log.lines);
	if (!state.paused)
		render();
}

// The app's name first, in the page and its tab, so dashboards of several previews can be told apart.
function setTitle(title) {
	if (!title || $("title").textContent === title)
		return;
	$("title").textContent = title;
	$("product").textContent = "fuse-preview";
	document.title = title + " · fuse-preview";
}

function setStatus(live) {
	const status = $("status");
	status.className = live ? "status live" : "status";
	status.textContent = live ? (state.paused ? "Paused" : "Live") : "fuse-preview is not running";
}

function render() {
	const apps = [...state.apps.values()];
	$("empty").hidden = apps.length > 0 || state.tab !== "performance";
	renderAppChoice(apps);
	if (state.tab !== "performance")
		return;
	renderPerformance(apps);
}

// ---- Tabs

export function showTab(tab) {
	state.tab = tab;
	for (const b of document.querySelectorAll("nav button")) {
		b.setAttribute("aria-selected", b.dataset.tab === tab);
		$(b.getAttribute("aria-controls")).hidden = b.dataset.tab !== tab;
	}
	$("performance-controls").hidden = tab !== "performance";
	if (tab === "network")
		pollNetwork();
	if (tab === "elements" && !tree.root)
		loadTree(false);
	render();
}
for (const b of document.querySelectorAll("nav button"))
	b.addEventListener("click", () => {
		showTab(b.dataset.tab);
		// The tab in the address, so it can be bookmarked.
		history.replaceState(null, "", b.dataset.tab === "performance" ? "#" : "#" + b.dataset.tab);
	});

// ---- Controls

$("window").addEventListener("change", e => { state.window = +e.target.value; render(); });
$("pause").addEventListener("click", e => {
	state.paused = !state.paused;
	e.target.setAttribute("aria-pressed", state.paused);
	e.target.textContent = state.paused ? "Resume" : "Pause";
	setStatus(true);
	if (!state.paused)
		render();
});
document.querySelector("details.table").addEventListener("toggle", () => render());
window.addEventListener("resize", () => render());
// A tab in the address (#elements, #network, #log) opens it.
if (["#elements", "#network", "#log"].includes(location.hash))
	showTab(location.hash.substring(1));
poll();
