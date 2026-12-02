// Elements: the tree of the app chosen, and the element selected in it, which the inspector
// shows. Design mode selects the element tapped in the app.

import { $, make, none, iconName, post, getJson } from "./dom.js";
import { state } from "./state.js";
import { inspect } from "./inspector.js";
import { showTab } from "./main.js";

export const tree = { app: 0, root: null, selected: null };

export function setDesign(on) {
	state.design = on;
	const button = $("design");
	button.setAttribute("aria-pressed", on);
	button.textContent = on ? "Design mode on" : "Design mode";
}
$("design").addEventListener("click", () => { post("/design?on=" + !state.design); setDesign(!state.design); });
$("refresh").addEventListener("click", () => loadTree(true));

export function renderAppChoice(apps) {
	const select = $("app");
	const connected = apps.filter(a => a.connected);
	select.hidden = connected.length < 2;
	const ids = connected.map(a => a.id).join();
	if (select.dataset.ids !== ids) {
		select.dataset.ids = ids;
		select.replaceChildren(...connected.map(app => {
			const option = make("option", null, app.device);
			option.value = app.id;
			return option;
		}));
	}
	if (!connected.some(a => a.id === tree.app) && connected.length)
		tree.app = connected[0].id;
	select.value = tree.app;
}
$("app").addEventListener("change", e => { tree.app = +e.target.value; loadTree(false); });

export async function loadTree(keepSelection) {
	const keep = keepSelection && tree.selected ? tree.selected.path : null;
	const answer = await getJson("/tree?app=" + tree.app);
	const holder = $("tree");
	tree.root = null;
	tree.selected = null;
	if (answer.error) {
		holder.replaceChildren(none(answer.error));
		return;
	}
	tree.root = answer;
	link(answer, null, 0);
	holder.replaceChildren(group([answer]));
	const kept = keep && find(n => n.path === keep);
	if (kept)
		select(kept, false);
	else if (state.selected && state.selected.app === tree.app)
		reveal(state.selected, false);
}

// Parents and depths, for revealing a node and moving through the tree.
function link(node, parent, depth) {
	node.parent = parent;
	node.depth = depth;
	for (const child of node.children || [])
		link(child, node, depth + 1);
}

function find(test, node = tree.root) {
	if (!node)
		return null;
	if (test(node))
		return node;
	for (const child of node.children || []) {
		const found = find(test, child);
		if (found)
			return found;
	}
	return null;
}

// What the element shows, after its type and name.
export function showLabel(node) {
	const text = node.text || node.placeholder;
	node.label.textContent = text ? iconName(text) || JSON.stringify(text) : "";
	node.label.hidden = !text;
}

function group(nodes) {
	const list = make("ul");
	list.setAttribute("role", "group");
	list.append(...nodes.map(node => nodeItem(node)));
	return list;
}

function nodeItem(node) {
	const item = make("li");
	item.setAttribute("role", "treeitem");
	const row = make("div", "row" + (node.visible === false ? " hidden" : ""));
	row.style.setProperty("--depth", node.depth);
	const twisty = make("span", "twisty");
	row.append(twisty, make("span", "tag", "<" + node.type));
	if (node.name)
		row.append(make("span", "name", "#" + node.name));
	node.label = make("span", "label");
	showLabel(node);
	row.append(node.label, make("span", "tag", ">"));
	if (node.file)
		row.append(make("span", "where", node.file + ":" + node.line));
	item.append(row);
	node.item = item;
	node.row = row;

	const hasChildren = (node.children || []).length > 0;
	twisty.textContent = hasChildren ? "▸" : "";
	if (hasChildren && node.depth < 3)
		expand(node, true);
	twisty.addEventListener("click", e => { e.stopPropagation(); expand(node, !node.open); });
	row.addEventListener("click", () => select(node, true));
	row.addEventListener("dblclick", () => expand(node, !node.open));
	return item;
}

// Children are made when first shown, so a large tree opens quickly.
function expand(node, open) {
	if (!(node.children || []).length)
		return;
	node.open = open;
	node.row.querySelector(".twisty").textContent = open ? "▾" : "▸";
	node.item.setAttribute("aria-expanded", open);
	if (open && !node.list) {
		node.list = group(node.children);
		node.item.append(node.list);
	}
	if (node.list)
		node.list.hidden = !open;
}

function select(node, highlight) {
	if (tree.selected && tree.selected.row)
		tree.selected.row.classList.remove("selected");
	tree.selected = node;
	// Rows are made as their parents open, so the ancestors open from the root down.
	const ancestors = [];
	for (let p = node.parent; p; p = p.parent)
		ancestors.unshift(p);
	for (const p of ancestors)
		expand(p, true);
	node.row.classList.add("selected");
	node.row.scrollIntoView({ block: "nearest" });
	// The app outlines this element alone, not all its line made (each item of an Each, or a
	// page the app keeps twice).
	if (highlight)
		post(`/highlight?app=${tree.app}&path=${encodeURIComponent(node.path)}&file=${encodeURIComponent(node.file || "")}&line=${node.line || 0}`);
	inspect(node);
}

// The element tapped in the app: at the path it sent, or (from an older app) the first made
// from its UX line.
export async function reveal(selected, reload = true) {
	if (state.tab !== "elements")
		showTab("elements");
	if (reload || tree.app !== selected.app) {
		tree.app = selected.app;
		$("app").value = selected.app;
		await loadTree(false);
		return;
	}
	const node = (selected.path && find(n => n.path === selected.path))
		|| find(n => n.file === selected.file && n.line === selected.line);
	if (node)
		select(node, false);
}

// Arrow keys move through the tree, as in a browser's inspector.
$("tree").addEventListener("keydown", e => {
	const node = tree.selected;
	if (!node)
		return;
	const shown = [];
	(function walk(n) { shown.push(n); if (n.open) for (const c of n.children || []) walk(c); })(tree.root);
	const at = shown.indexOf(node);
	if (e.key === "ArrowDown" && at < shown.length - 1)
		select(shown[at + 1], true);
	else if (e.key === "ArrowUp" && at > 0)
		select(shown[at - 1], true);
	else if (e.key === "ArrowRight")
		node.open ? (node.children.length && select(node.children[0], true)) : expand(node, true);
	else if (e.key === "ArrowLeft")
		node.open ? expand(node, false) : (node.parent && select(node.parent, true));
	else
		return;
	e.preventDefault();
});
