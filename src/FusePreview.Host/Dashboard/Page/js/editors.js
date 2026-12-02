// An editor for each kind of property the inspector can change: a list for choices, four
// fields for sides and corners, a size and its unit, a color, or a field.

import { make } from "./dom.js";

// Properties with a few values, chosen from a list.
const CHOICES = {
	Alignment: ["Default", "Left", "HorizontalCenter", "Right", "Top", "VerticalCenter", "Bottom", "TopLeft", "TopCenter",
		"TopRight", "CenterLeft", "Center", "CenterRight", "BottomLeft", "BottomCenter", "BottomRight"],
	Visibility: ["Visible", "Hidden", "Collapsed"],
	HitTestMode: ["None", "LocalVisual", "LocalBounds", "Children", "LocalVisualAndChildren", "LocalBoundsAndChildren"],
	Layer: ["Layout", "Background", "Overlay", "Underlay"],
	TextWrapping: ["Wrap", "NoWrap"],
	TextAlignment: ["Left", "Center", "Right"],
	ClipToBounds: ["true", "false"],
	IsEnabled: ["true", "false"],
};

// Properties of four numbers: what each is, and its short name.
const SIDES = {
	Margin: [["left", "L"], ["top", "T"], ["right", "R"], ["bottom", "B"]],
	Padding: [["left", "L"], ["top", "T"], ["right", "R"], ["bottom", "B"]],
	CornerRadius: [["top left", "TL"], ["top right", "TR"], ["bottom right", "BR"], ["bottom left", "BL"]],
};

const SIZES = new Set(["Width", "Height", "MinWidth", "MinHeight", "MaxWidth", "MaxHeight"]);
const NUMBERS = { Opacity: { min: 0, max: 1, step: 0.1 }, FontSize: { min: 1, step: 1 } };

function field(type, label, value) {
	const input = make("input");
	input.type = type;
	input.value = input.defaultValue = value;
	input.spellcheck = false;
	input.autocomplete = "off";
	input.setAttribute("aria-label", label);
	if (type === "number")
		input.step = "any";
	return input;
}

function choice(label, options, value) {
	const select = make("select");
	select.setAttribute("aria-label", label);
	for (const option of options.includes(value) ? options : [value, ...options])
		select.append(new Option(option, option, false, option === value));
	return select;
}

// A field with a short name or unit beside it, in one box.
function affixed(input, before, after) {
	const part = make("label", "field");
	if (before)
		part.append(make("span", "affix", before));
	part.append(input);
	if (after)
		part.append(make("span", "affix", after));
	return part;
}

const numbers = value => value.split(",").map(n => n.trim());
const hexByte = n => Math.round(Math.min(1, Math.max(0, n)) * 255).toString(16).padStart(2, "0");

// An editor for a property: its element, and read() for the value as UX writes it (null while
// it is not one). Each change calls commit.
export function editor(name, value, commit) {
	const box = make("div", "editor");
	const done = input => {
		// A number field left with no number (or none it could read) shows its value again.
		if (input.type === "number")
			input.addEventListener("blur", () => { if (input.value === "") input.value = input.defaultValue; });
		input.addEventListener("change", commit);
		input.addEventListener("keydown", e => { if (e.key === "Enter") commit(); });
		return input;
	};

	if (CHOICES[name]) {
		const select = done(choice(name, CHOICES[name], value));
		box.append(select);
		return { box, read: () => select.value };
	}

	if (SIDES[name]) {
		const parts = numbers(value);
		const inputs = SIDES[name].map(([side, short], i) => {
			const input = done(field("number", name + " " + side, parts[i] ?? "0"));
			const part = affixed(input, short);
			part.title = side;
			box.append(part);
			return input;
		});
		box.classList.add("four");
		return { box, read: () => inputs.some(i => i.value === "") ? null : inputs.map(i => i.value).join(", ") };
	}

	if (SIZES.has(name)) {
		// auto shows alone; another unit shows the size before it.
		const match = /^(-?[\d.]+)(%|px)?$/.exec(value);
		const unit = done(choice(name + " unit", ["auto", "pt", "%", "px"], match ? match[2] || "pt" : "auto"));
		const amount = done(field("number", name, match ? match[1] : ""));
		const amountPart = affixed(amount);
		const showUnit = () => {
			amountPart.hidden = unit.value === "auto";
			if (amountPart.hidden)
				amount.value = "";
		};
		unit.addEventListener("change", () => { showUnit(); if (!amountPart.hidden && amount.value === "") amount.focus(); }, { capture: true });
		showUnit();
		box.append(amountPart, unit);
		box.classList.add("size");
		return { box, read: () => unit.value === "auto" ? "auto"
			: amount.value === "" ? null : amount.value + (unit.value === "pt" ? "" : unit.value) };
	}

	if (name === "Color") {
		// "#rrggbb" or "#rrggbbaa", as the app shows colors; older apps show "r, g, b, a".
		if (value.includes(","))
			value = "#" + numbers(value).map((n, i) => i < 3 || Number(n) < 1 ? hexByte(Number(n)) : "").join("");
		const m = /^#([\da-f]{6})([\da-f]{2})?$/i.exec(value);
		const rgb = "#" + (m ? m[1] : "000000").toLowerCase();
		const percent = m && m[2] ? Math.round(parseInt(m[2], 16) / 255 * 100) : 100;
		const picker = done(field("color", name, rgb));
		const text = done(field("text", name + " hex", rgb));
		const alpha = done(field("number", name + " alpha", String(percent)));
		Object.assign(alpha, { min: 0, max: 100, step: 1, title: "alpha" });
		const swatch = make("label", "swatch");
		const show = () => {
			swatch.style.setProperty("--color", picker.value);
			swatch.style.setProperty("--alpha", Math.min(100, Math.max(0, Number(alpha.value) || 0)) / 100);
		};
		picker.addEventListener("input", () => { text.value = picker.value; show(); });
		text.addEventListener("input", () => { if (/^#[\da-f]{6}$/i.test(text.value)) { picker.value = text.value; show(); } });
		alpha.addEventListener("input", show);
		show();
		swatch.append(picker);
		const hexPart = affixed(text);
		hexPart.classList.add("hex");
		box.append(swatch, hexPart, affixed(alpha, null, "%"));
		box.classList.add("color");
		return { box, read: () => {
			const c = /^#?([\da-f]{6})$/i.exec(text.value.trim());
			if (!c || alpha.value === "")
				return null;
			const a = Math.min(100, Math.max(0, Number(alpha.value))) / 100;
			return "#" + c[1].toLowerCase() + (a < 1 ? hexByte(a) : "");
		} };
	}

	const input = done(field(NUMBERS[name] ? "number" : "text", name, value));
	Object.assign(input, NUMBERS[name] || {});
	box.append(affixed(input, null, name === "FontSize" ? "pt" : null));
	const range = NUMBERS[name];
	return { box, read: () => {
		if (!range)
			return input.value;
		if (input.value === "")
			return null;
		// Kept in its range: an opacity of 3 is 1.
		const n = Math.min(range.max ?? Infinity, Math.max(range.min ?? -Infinity, Number(input.value)));
		return String(n);
	} };
}
