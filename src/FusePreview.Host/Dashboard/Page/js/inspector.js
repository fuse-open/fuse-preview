// The inspector: the element selected in the tree, its properties by section, each with an
// editor that sets it in the running app, and the data its bindings see.

import { $, make, none, iconName, post, getJson } from "./dom.js";
import { tree, showLabel } from "./elements.js";
import { editor } from "./editors.js";

// What the app works out itself, which cannot be set.
const READ_ONLY = new Set(["ActualSize", "ActualPosition", "IsVisible"]);

// The inspector's sections, and the properties in each; others go last.
const SECTIONS = [
	["Layout", ["ActualSize", "ActualPosition", "Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight",
		"Margin", "Padding", "Alignment", "Layer"]],
	["Text", ["Value", "FontSize", "TextWrapping", "TextAlignment"]],
	["Appearance", ["Color", "CornerRadius", "Opacity", "Visibility", "IsVisible", "ClipToBounds"]],
	["Interaction", ["IsEnabled", "HitTestMode"]],
];

export async function inspect(node) {
	const answer = await getJson(`/inspect?app=${tree.app}&target=${encodeURIComponent(node.path)}`);
	if (tree.selected === node)
		showInspected(node, answer);
}

function showInspected(node, answer) {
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
	details.replaceChildren(head, where, properties(node, answer), make("h4", null, "Data"));
	const data = answer.data || [];
	if (!data.length)
		details.append(none("No data context."));
	for (const context of data)
		details.append(make("div", "where", "from " + context.from), make("pre", null, context.value));
}

// The element's properties by section, each that can be set with an editor that suits it: a
// change sets it in the app (until it reloads) and shows the element again; Escape puts the
// values back.
function properties(node, answer) {
	const all = answer.properties || [];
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
		wrapper.append(make("h4", null, title), table);
	}
	wrapper.append(make("p", "hint", "Changes apply to the running app until it reloads; bindings and animations may set them again."));
	return wrapper;
}

function property(row, node, answer, name, value) {
	row.insertCell().textContent = name;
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
		// What was being typed in or chosen keeps the focus in the new table.
		const details = $("details");
		const active = details.contains(document.activeElement) ? document.activeElement.getAttribute("aria-label") : null;
		const scroll = details.scrollTop;
		showInspected(node, result);
		details.scrollTop = scroll;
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
