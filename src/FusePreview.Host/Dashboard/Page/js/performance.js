// Performance: a tile per app with its latest measures, a chart per measure over the time
// range chosen, and the latest samples as a table.

import { $, make, format } from "./dom.js";
import { state, color } from "./state.js";

// An app's samples are [time, memory, frame rate, longest frame, slow frames, elements], one a
// second; each chart draws the measure at its key.
const charts = [
	{ key: 1, title: "Memory", unit: "MB", sub: "The app's memory: footprint on iOS, resident on Android", digits: 1 },
	{ key: 2, title: "Frame rate", unit: "fps", sub: "Frames drawn each second; the screen's rate is the most an app gets", digits: 0, min: 60 },
	{ key: 3, title: "Longest frame", unit: "ms", sub: "The slowest frame each second; above 33 ms is a visible stutter", digits: 0, min: 40 },
	{ key: 5, title: "Elements", unit: "", sub: "Elements in the app; a count that only grows can mean a leak", digits: 0 },
];

const GLYPHS = { reload: "↻", rebuild: "⚒", error: "!", connect: "•" };

function glyph(event) { return GLYPHS[event.kind] || "•"; }

function inWindow(app) { return app.samples.filter(s => s[0] >= state.now - state.window); }

// The tiles, charts and table, for the apps' samples in the time range shown.
export function renderPerformance(apps) {
	renderTiles(apps);
	renderCharts(apps);
	renderTable(apps);
}

function renderTiles(apps) {
	const tiles = $("tiles");
	tiles.textContent = "";
	for (const app of apps) {
		const samples = inWindow(app);
		const last = samples[samples.length - 1];
		const recent = samples.slice(-5);
		const fps = recent.length ? recent.reduce((sum, s) => sum + s[2], 0) / recent.length : null;
		const slow = samples.filter(s => s[0] >= state.now - 60).reduce((sum, s) => sum + s[4], 0);
		const memory = samples.filter(s => s[1] >= 0);
		const change = memory.length > 1 ? memory[memory.length - 1][1] - memory[0][1] : null;

		const h = make("h2");
		const key = make("span", "key");
		key.style.background = color(app);
		h.append(key, app.device);
		if (!app.connected)
			h.append(make("span", "off", "disconnected"));
		// [label, value, change in memory, note]: the labels in a row, then the values in the next.
		const stats = [
			["Memory", last ? format(last[1], 1) + " MB" : "–", change],
			["Frame rate", fps == null ? "–" : format(fps, 0) + " fps"],
			["Slow frames", last ? format(slow, 0) : "–", null, "in the last minute"],
			["Elements", last ? format(last[5], 0) : "–"],
		];
		const dl = make("dl");
		dl.append(...stats.map(([label]) => make("dt", null, label)), ...stats.map(([, value, change, note]) => stat(value, change, note)));
		const tile = make("div", "app");
		tile.append(h, dl);
		tiles.append(tile);
	}
}

function stat(value, change, note) {
	const dd = make("dd", null, value);
	if (change != null && Math.abs(change) >= 0.1)
		dd.append(make("span", "delta " + (change > 0 ? "up" : "down"), (change > 0 ? "▲ +" : "▼ −") + format(Math.abs(change), 1) + " MB in view"));
	else if (note)
		dd.append(make("span", "delta", note));
	return dd;
}

// A clean step (1, 2, 2.5 or 5 times a power of ten) for about four gridlines, and the top
// of the axis, a whole number of steps at or above value.
function ticks(value) {
	if (!(value > 0))
		value = 1;
	const power = Math.pow(10, Math.floor(Math.log10(value / 4)));
	const step = [1, 2, 2.5, 5, 10].map(m => m * power).find(s => value / s <= 4.5);
	// A value a hair over a gridline (60.1 fps) keeps it as the top.
	return { step, max: Math.max(1, Math.ceil(value / step - 0.02)) * step };
}

const SVG = "http://www.w3.org/2000/svg";
function el(name, attrs, parent) {
	const e = document.createElementNS(SVG, name);
	for (const k in attrs)
		e.setAttribute(k, attrs[k]);
	if (parent)
		parent.appendChild(e);
	return e;
}

function renderCharts(apps) {
	const container = $("charts");
	if (container.childNodes.length === 0)
		for (const chart of charts) {
			const card = make("div", "card");
			const svg = el("svg", { height: 180, role: "img", "aria-label": chart.title + " over time" });
			const tip = make("div", "tooltip");
			tip.hidden = true;
			card.append(make("h3", null, chart.title + (chart.unit ? " (" + chart.unit + ")" : "")), make("p", "sub", chart.sub),
				make("div", "legend"), svg, tip);
			container.append(card);
			chart.card = card;
			svg.addEventListener("pointermove", e => hover(chart, e));
			svg.addEventListener("pointerleave", () => unhover(chart));
		}
	for (const chart of charts)
		drawChart(chart, apps);
}

function drawChart(chart, apps) {
	const svg = chart.card.querySelector("svg");
	const legend = chart.card.querySelector(".legend");
	const width = svg.clientWidth || 560, height = 180;
	const left = 44, right = 12, top = 16, bottom = 22;
	const t0 = state.now - state.window, t1 = state.now;
	const series = apps.map(app => ({ app, points: inWindow(app).filter(s => s[chart.key] >= 0) }));
	const { max, step } = ticks(Math.max(chart.min || 0, ...series.flatMap(s => s.points.map(p => p[chart.key]))));
	const x = t => left + (t - t0) / (t1 - t0) * (width - left - right);
	const y = v => top + (1 - v / max) * (height - top - bottom);
	chart.scale = { x, t0, t1, left, right, width, series };

	svg.textContent = "";
	svg.setAttribute("viewBox", `0 0 ${width} ${height}`);
	for (let v = 0; v <= max + step / 2; v += step) {
		el("line", { class: v === 0 ? "baseline" : "grid", x1: left, x2: width - right, y1: y(v), y2: y(v) }, svg);
		el("text", { x: left - 6, y: y(v) + 4, "text-anchor": "end" }, svg).textContent = format(v, step < 1 ? 1 : 0);
	}
	for (let m = Math.ceil(state.window / 60) ; m >= 0; m -= state.window > 300 ? 5 : 1) {
		const t = t1 - m * 60;
		if (t < t0)
			continue;
		el("text", { x: x(t), y: height - 4, "text-anchor": m === 0 ? "end" : "middle" }, svg).textContent = m === 0 ? "now" : `−${m} min`;
	}
	for (const e of state.events) {
		if (e.t < t0)
			continue;
		const cls = e.kind === "error" ? "error" : "";
		el("line", { class: "event " + cls, x1: x(e.t), x2: x(e.t), y1: top, y2: height - bottom }, svg);
		el("text", { class: "glyph " + cls, x: x(e.t), y: top - 4 }, svg).textContent = glyph(e);
	}
	for (const { app, points } of series) {
		if (points.length === 0)
			continue;
		let d = "", last = -Infinity;
		for (const p of points) {
			// A gap of more than three seconds (the app was gone) breaks the line.
			d += (p[0] - last > 3 ? "M" : "L") + x(p[0]).toFixed(1) + "," + y(p[chart.key]).toFixed(1);
			last = p[0];
		}
		el("path", { class: "line", d, stroke: color(app) }, svg);
		const end = points[points.length - 1];
		el("circle", { cx: x(end[0]), cy: y(end[chart.key]), r: 4, fill: color(app), stroke: "var(--surface)", "stroke-width": 2 }, svg);
	}
	chart.crosshair = el("line", { class: "crosshair", y1: top, y2: height - bottom, visibility: "hidden" }, svg);

	legend.textContent = "";
	if (apps.length > 1)
		for (const app of apps) {
			const key = make("span", null, app.device + (app.connected ? "" : " (disconnected)"));
			key.style.setProperty("--key", color(app));
			legend.append(key);
		}
}

function hover(chart, event) {
	const s = chart.scale;
	if (!s)
		return;
	const rect = chart.card.querySelector("svg").getBoundingClientRect();
	const px = (event.clientX - rect.left) * (s.width / rect.width);
	const t = s.t0 + (px - s.left) / (s.width - s.left - s.right) * (s.t1 - s.t0);
	// The nearest sample of any app.
	let nearest = null;
	for (const { points } of s.series)
		for (const p of points)
			if (nearest == null || Math.abs(p[0] - t) < Math.abs(nearest - t))
				nearest = p[0];
	if (nearest == null)
		return unhover(chart);

	chart.crosshair.setAttribute("x1", s.x(nearest));
	chart.crosshair.setAttribute("x2", s.x(nearest));
	chart.crosshair.setAttribute("visibility", "visible");

	const tip = chart.card.querySelector(".tooltip");
	const ago = Math.round(state.now - nearest);
	tip.replaceChildren(make("div", "when", ago <= 0 ? "now" : ago < 60 ? `${ago} s ago` : `${Math.floor(ago / 60)} min ${ago % 60} s ago`));
	for (const { app, points } of s.series) {
		const p = points.reduce((best, q) => best == null || Math.abs(q[0] - nearest) < Math.abs(best[0] - nearest) ? q : best, null);
		if (!p || Math.abs(p[0] - nearest) > 1.5)
			continue;
		const key = make("i");
		key.style.background = color(app);
		const row = make("div", "row");
		row.append(key, make("b", null, format(p[chart.key], chart.digits) + (chart.unit ? " " + chart.unit : "")), make("span", null, app.device));
		tip.append(row);
	}
	for (const e of state.events.filter(e => Math.abs(e.t - nearest) <= 1.5))
		tip.append(make("div", "ev " + (e.kind === "error" ? "error" : ""), glyph(e) + " " + e.text));
	tip.hidden = false;
	const cardRect = chart.card.getBoundingClientRect();
	const left = event.clientX - cardRect.left + 14;
	tip.style.left = Math.min(left, cardRect.width - tip.offsetWidth - 8) + "px";
	tip.style.top = (event.clientY - cardRect.top + 14) + "px";
}

function unhover(chart) {
	if (chart.crosshair)
		chart.crosshair.setAttribute("visibility", "hidden");
	chart.card.querySelector(".tooltip").hidden = true;
}

function renderTable(apps) {
	const holder = $("table");
	if (!holder.closest("details").open)
		return;
	const table = make("table");
	table.createTHead().insertRow().append(...["App", "Seconds ago", "Memory (MB)", "Frame rate (fps)", "Longest frame (ms)", "Slow frames", "Elements"]
		.map(name => make("th", null, name)));
	const body = table.createTBody();
	for (const app of apps)
		for (const s of app.samples.slice(-10).reverse()) {
			const row = body.insertRow();
			for (const value of [app.device, format(state.now - s[0], 0), format(s[1], 1), format(s[2], 0), format(s[3], 0), format(s[4], 0), format(s[5], 0)])
				row.insertCell().textContent = value;
		}
	holder.replaceChildren(table);
}
