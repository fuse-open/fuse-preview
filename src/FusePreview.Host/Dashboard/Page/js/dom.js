// Small helpers for making the page's elements and asking fuse-preview for data.

export const $ = id => document.getElementById(id);

// An element with a class and text, either optional.
export function make(tag, className, text) {
	const e = document.createElement(tag);
	if (className)
		e.className = className;
	if (text != null)
		e.textContent = text;
	return e;
}

// "icon U+EDFC" for text that is only glyphs of Unicode's private use areas, which icon fonts
// draw pictures with and the page has no font for; null for other text.
export function iconName(text) {
	if (typeof text !== "string")
		return null;
	const glyphs = [];
	for (const c of text) {
		const code = c.codePointAt(0);
		if ((code >= 0xE000 && code <= 0xF8FF) || code >= 0xF0000)
			glyphs.push("U+" + code.toString(16).toUpperCase());
		else if (c !== " ")
			return null;
	}
	return glyphs.length ? "icon " + glyphs.join(" ") : null;
}

// What shows where there is nothing to show.
export const none = text => make("p", "none", text);

// A table of name and value rows.
export function pairs(rows) {
	const table = make("table");
	const body = table.createTBody();
	for (const [name, value] of rows) {
		const row = body.insertRow();
		row.insertCell().textContent = name;
		row.insertCell().textContent = value;
	}
	return table;
}

export function colgroup(widths) {
	const group = make("colgroup");
	for (const width of widths) {
		const col = make("col");
		col.style.width = width;
		group.append(col);
	}
	return group;
}

// A number, or a dash for a missing one (null, or -1 where the platform does not tell).
export function format(value, digits) {
	if (value == null || value === -1)
		return "–";
	return value.toLocaleString(undefined, { minimumFractionDigits: digits, maximumFractionDigits: digits });
}

// Changes go by POST, with a header a page elsewhere cannot send.
export function post(path) {
	return fetch(path, { method: "POST", headers: { "X-Fuse-Preview": "1" } });
}

export async function getJson(path) {
	return (await fetch(path, { cache: "no-store" })).json();
}
