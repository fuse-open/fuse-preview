// The inspector: the element selected in the tree, its properties by section, each with an
// editor that sets it in the running app, and the data its bindings see. What was changed in
// the app can be saved to the element's UX file, or undone.

import { $, make, none, iconName, post, getJson } from "./dom.js";
import { tree, showLabel } from "./elements.js";
import { editor } from "./editors.js";

// What the app works out itself, which cannot be set.
const READ_ONLY = new Set(["IsVisible"]);

// Shown in the box model rather than as rows.
const IN_BOX = new Set(["ActualSize", "ActualPosition"]);

// The inspector's sections, and the properties in each; others go last.
const SECTIONS = [
	["Layout", ["Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight", "Margin", "Padding", "Alignment", "Layer"]],
	["Text", ["Value", "FontSize", "TextWrapping", "TextAlignment"]],
	["Appearance", ["Color", "CornerRadius", "Opacity", "Visibility", "IsVisible", "ClipToBounds"]],
	["Interaction", ["IsEnabled", "HitTestMode"]],
];

// The changes made in the app to the element shown (by app and path): name → { from, to }.
// saved: the file and line they were last saved to, which the bar says until another change.
const changes = { key: null, list: new Map(), saved: null, error: null };

export async function inspect(node) {
	const answer = await getJson(`/inspect?app=${tree.app}&target=${encodeURIComponent(node.path)}`);
	if (tree.selected === node)
		showInspected(node, answer);
}

function showInspected(node, answer) {
	const key = tree.app + "/" + node.path;
	if (changes.key !== key)
		Object.assign(changes, { key, list: new Map(), saved: null, error: null });
	const details = $("details");
	if (answer.error) {
		details.replaceChildren(none(answer.error));
		return;
	}
	const head = make("div", "head");
	head.append(make("h2", null, "<" + answer.type + (answer.name ? " #" + answer.name : "") + ">"));
	if (answer.file) {
		const open = make("a", null, "Open in editor");
		open.title = "Shows this line in the editors connected to fuse-preview";
		open.addEventListener("click", () => post(`/reveal?file=${encodeURIComponent(answer.file)}&line=${answer.line}`));
		head.append(open);
	}
	const where = make("div", "where");
	if (answer.file)
		where.append(make("span", "file", answer.file + ":" + answer.line));
	const path = make("span", "path", "path " + (answer.path || "(root)"));
	path.title = path.textContent;
	where.append(path);
	details.replaceChildren(head, where, changeBar(node, answer), properties(node, answer), make("h4", null, "Data"));
	const data = answer.data || [];
	if (!data.length)
		details.append(none("No data context."));
	for (const context of data)
		details.append(make("div", "where", "from " + context.from), make("pre", null, context.value));
}

// What was changed in the app, to save to the element's line or undo; or that it was saved.
function changeBar(node, answer) {
	const bar = make("div", "changes");
	const names = [...changes.list.keys()];
	if (!names.length) {
		bar.hidden = !changes.saved;
		bar.append(make("span", "saved", `Saved to ${changes.saved}; the app reloads with it.`));
		return bar;
	}
	bar.append(make("span", null, `Changed in the app: ${names.join(", ")}`));
	const save = make("button", "primary", answer.file ? "Save to " + answer.file + ":" + answer.line : "Save");
	save.disabled = !answer.file;
	save.title = answer.file ? "Writes these values into the element's tag in the UX file" : "This element was not made from a UX file of the project.";
	save.addEventListener("click", async () => {
		save.disabled = true;
		// UX has no "auto" size: the attribute goes, and the size is worked out again.
		const list = [...changes.list].map(([name, c]) => [name, c.to === "auto" ? null : c.to]);
		const result = await (await post(`/save?file=${encodeURIComponent(answer.file)}&line=${answer.line}&tag=${encodeURIComponent(answer.type)}`
			+ `&changes=${encodeURIComponent(JSON.stringify(list))}`)).json();
		if (result.error)
			changes.error = result.error;
		else
			Object.assign(changes, { list: new Map(), saved: answer.file + ":" + answer.line, error: null });
		refresh(node, answer);
	});
	const undo = make("button", null, "Undo");
	undo.title = "Sets the values back in the app";
	undo.addEventListener("click", async () => {
		undo.disabled = true;
		let last = answer;
		for (const [name, c] of changes.list) {
			const result = await (await post(`/set?app=${tree.app}&target=${encodeURIComponent(answer.path || "")}`
				+ `&name=${encodeURIComponent(name)}&value=${encodeURIComponent(c.from)}`)).json();
			if (!result.error)
				last = result;
		}
		Object.assign(changes, { list: new Map(), error: null });
		refresh(node, last);
	});
	bar.append(make("span", "actions"));
	bar.lastChild.append(undo, save);
	if (changes.error)
		bar.append(make("div", "problem", changes.error));
	return bar;
}

// Shows the element again where the reader was.
function refresh(node, answer) {
	if (tree.selected !== node)
		return;
	const details = $("details");
	const scroll = details.scrollTop;
	showInspected(node, answer);
	details.scrollTop = scroll;
}

// The element's properties by section, each that can be set with an editor that suits it: a
// change sets it in the app (until it reloads) and shows the element again; Escape puts the
// values back.
function properties(node, answer) {
	const all = (answer.properties || []).filter(([name]) => !IN_BOX.has(name));
	const wrapper = make("div", "properties");
	const placed = new Set();
	const sections = SECTIONS.map(([title, names]) => {
		const rows = all.filter(([name]) => names.includes(name));
		rows.sort((a, b) => names.indexOf(a[0]) - names.indexOf(b[0]));
		rows.forEach(r => placed.add(r));
		return [title, rows];
	});
	sections.push(["Other", all.filter(r => !placed.has(r))]);

	for (const [title, rows] of sections) {
		if (!rows.length)
			continue;
		const table = make("table");
		const body = table.createTBody();
		for (const [name, value] of rows)
			property(body.insertRow(), node, answer, name, value);
		wrapper.append(make("h4", null, title));
		if (title === "Layout")
			wrapper.append(boxModel(answer));
		wrapper.append(table);
	}
	wrapper.append(make("p", "hint", "Changes apply to the running app until it reloads (bindings and animations may set them again); save them to keep them."));
	return wrapper;
}

// Where the element is and the space around it, as a browser's inspector draws it: its
// position in its parent, its margin, its padding and its size. A number in the margin or the
// padding goes to its field below.
function boxModel(answer) {
	const values = new Map(answer.properties || []);
	const size = values.get("ActualSize");
	if (!size)
		return make("div");
	const sides = name => (values.get(name) || "0, 0, 0, 0").split(",").map(n => n.trim());
	const [x, y] = (values.get("ActualPosition") || "").split(",").map(n => n.trim());

	// A layer: its name, a value on each side ([left, top, right, bottom]), and what is inside.
	const layer = (name, [left, top, right, bottom], inside, field) => {
		const box = make("div", "layer " + name);
		box.append(make("span", "name", name));
		for (const [side, value] of [["top", top], ["left", left], ["right", right], ["bottom", bottom]]) {
			const shown = value == null || value === "" || Number(value) === 0 ? "–" : value;
			const cell = make("span", "side " + side, shown);
			if (field) {
				cell.classList.add("editable");
				cell.title = `${field} ${side}: ${value}`;
				cell.addEventListener("click", () => {
					const input = $("details").querySelector(`[aria-label="${field} ${side}"]`);
					input?.focus();
					input?.select();
				});
			}
			box.append(cell);
		}
		box.append(inside);
		return box;
	};
	const content = make("div", "content", size);
	const padding = layer("padding", sides("Padding"), content, "Padding");
	const margin = layer("margin", sides("Margin"), padding, "Margin");
	const position = layer("position", [x, y, null, null], margin);
	position.title = "Where it is in its parent, in points";
	const model = make("div", "box-model");
	model.append(position);
	return model;
}

function property(row, node, answer, name, value) {
	row.insertCell().textContent = name;
	if (changes.list.has(name)) {
		row.className = "changed";
		row.title = "Was " + changes.list.get(name).from;
	}
	const cell = row.insertCell();
	const icon = iconName(value);
	if (READ_ONLY.has(name) || icon) {
		cell.append(make("span", "fixed", icon || value));
		return;
	}
	const problem = make("div", "problem");
	problem.hidden = true;
	let busy = false;
	const edit = editor(name, value, async () => {
		const wanted = edit.read();
		if (wanted == null || wanted === value || busy)
			return;
		busy = true;
		edit.box.classList.add("busy");
		const result = await (await post(`/set?app=${tree.app}&target=${encodeURIComponent(answer.path || "")}`
			+ `&name=${encodeURIComponent(name)}&value=${encodeURIComponent(wanted)}`)).json();
		busy = false;
		edit.box.classList.remove("busy");
		if (tree.selected !== node)
			return;
		if (result.error) {
			problem.textContent = result.error;
			problem.hidden = false;
			edit.box.classList.add("invalid");
			return;
		}
		node.text = result.text;
		node.placeholder = result.placeholder;
		showLabel(node);
		remember(name, value, wanted);
		// What was being typed in or chosen keeps the focus in the new table.
		const details = $("details");
		const active = details.contains(document.activeElement) ? document.activeElement.getAttribute("aria-label") : null;
		refresh(node, result);
		if (active)
			details.querySelector(`[aria-label="${active}"]`)?.focus();
	});
	edit.box.addEventListener("keydown", e => {
		if (e.key === "Escape")
			showInspected(node, answer);
	});
	edit.box.addEventListener("input", () => {
		problem.hidden = true;
		edit.box.classList.remove("invalid");
	});
	cell.append(edit.box, problem);
}

// A change made in the app, with the value it had before the first; one set back is no change.
function remember(name, from, to) {
	const first = changes.list.get(name)?.from ?? from;
	if (to === first)
		changes.list.delete(name);
	else
		changes.list.set(name, { from: first, to });
	Object.assign(changes, { saved: null, error: null });
}
