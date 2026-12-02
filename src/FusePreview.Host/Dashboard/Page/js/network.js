// Network: the apps' requests and WebSockets while the page is open, and the one selected:
// its headers and bodies, or a WebSocket's messages.

import { $, make, none, pairs, colgroup, post, getJson } from "./dom.js";
import { state } from "./state.js";

// nothing: no library of the apps reports; list: how the selected WebSocket's message list was scrolled.
const net = { requests: new Map(), change: 0, cleared: -1, selected: null, view: "headers", message: null,
	failedOnly: false, polling: false, nothing: false, list: null };

const keyOf = r => r.app + "/" + r.id;
const isSocket = r => r.kind === "websocket";
const isFailed = r => r.failed || r.status >= 400;

export async function pollNetwork() {
	if (net.polling)
		return;
	net.polling = true;
	try {
		while (state.tab === "network") {
			try {
				const answer = await getJson(`/network?since=${net.change}&cleared=${net.cleared}`);
				if (answer.cleared !== net.cleared) {
					net.requests.clear();
					net.cleared = answer.cleared;
				}
				for (const r of answer.requests)
					net.requests.set(keyOf(r), r);
				net.change = answer.change;
				net.nothing = answer.reporting === 0;
				showMissing(answer.missing || []);
				if (answer.requests.length || !$("requests").firstChild)
					renderRequests();
			} catch (e) { }
			await new Promise(resolve => setTimeout(resolve, 1000));
		}
	} finally {
		net.polling = false;
	}
}

// What the apps' libraries cannot report, as they are older than the hooks it takes.
function showMissing(missing) {
	const note = $("missing");
	note.hidden = !missing.length;
	note.textContent = missing.map(m => `${m.shows[0].toUpperCase() + m.shows.slice(1)} do not show here: that needs ${m.needs}.`).join(" ");
}

function bytes(n) {
	if (n == null)
		return "–";
	if (n < 1024)
		return n + " B";
	if (n < 1048576)
		return (n / 1024).toFixed(1) + " KB";
	return (n / 1048576).toFixed(1) + " MB";
}

function seconds(ms) {
	return ms < 1000 ? ms + " ms" : (ms / 1000).toFixed(ms < 60000 ? 1 : 0) + " s";
}

// Name: value lines, as getAllResponseHeaders gives them.
function headerPairs(text) {
	return (text || "").split(/\r?\n/).filter(l => l.includes(":")).map(l => [l.substring(0, l.indexOf(":")).trim(), l.substring(l.indexOf(":") + 1).trim()]);
}

function contentType(r) {
	if (isSocket(r))
		return "websocket";
	const type = headerPairs(r.responseHeaders).find(([k]) => k.toLowerCase() === "content-type");
	if (!type)
		return r.status == null ? "" : "–";
	const t = type[1].split(";")[0];
	return t.substring(t.indexOf("/") + 1);
}

function statusText(r) {
	if (r.failed)
		return "failed";
	if (isSocket(r) && r.closed)
		return "closed";
	return r.status == null ? "pending" : String(r.status);
}

function shownRequests() {
	const filter = $("filter").value.trim().toLowerCase();
	return [...net.requests.values()]
		.filter(r => !filter || r.url.toLowerCase().includes(filter))
		.filter(r => !net.failedOnly || isFailed(r));
}

function renderRequests() {
	const requests = shownRequests();
	const apps = new Set(requests.map(r => r.app));
	const longest = Math.max(1, ...requests.map(r => r.duration || 0));
	const failed = requests.filter(isFailed).length;
	$("summary").textContent = requests.length
		? `${requests.length} request${requests.length === 1 ? "" : "s"} · ${bytes(requests.reduce((sum, r) => sum + (r.size || 0), 0))}${failed ? ` · ${failed} failed` : ""}`
		: "";

	const holder = $("requests");
	if (!requests.length) {
		holder.replaceChildren(none(net.requests.size ? "No request matches."
			: net.nothing ? "Nothing to show: this app's libraries are older than the network reporting (see above)."
			: "No requests yet. The app's requests and WebSockets show here while this page is open."));
		return;
	}
	const columns = [["Status", "7em"], ["Method", "5.5em"], ["Name", "auto"], ["Type", "7.5em"], ["Size", "6em", "num"], ["Time", "5.5em", "num"], ["", "18%"]];
	if (apps.size > 1)
		columns.splice(2, 0, ["App", "8em"]);
	const table = make("table");
	table.append(colgroup(columns.map(([, width]) => width)));
	table.createTHead().insertRow().append(...columns.map(([name, , cls]) => make("th", cls, name)));
	const body = table.createTBody();
	for (const r of requests) {
		const row = body.insertRow();
		if (net.selected === keyOf(r))
			row.className = "selected";
		row.append(make("td", isFailed(r) ? "failed" : r.status == null ? "pending" : null, statusText(r)), make("td", null, r.method));
		if (apps.size > 1)
			row.append(make("td", null, (state.apps.get(r.app) || {}).device || "App " + r.app));
		const time = r.duration == null ? (isSocket(r) && r.status === 101 ? "open" : "…") : isSocket(r) ? seconds(r.duration) : r.duration + " ms";
		row.append(nameCell(r), make("td", null, contentType(r)), make("td", "num", bytes(r.size)), make("td", "num", time), barCell(r, longest));
		row.addEventListener("click", () => {
			if (net.selected !== keyOf(r)) {
				net.selected = keyOf(r);
				net.message = null;
				// A WebSocket shows its messages where a request's body was shown; the other way
				// round, renderRequest falls back to the headers.
				if (isSocket(r) && net.view !== "headers")
					net.view = "messages";
			}
			renderRequests();
		});
	}
	const scroll = holder.scrollTop;
	holder.replaceChildren(table);
	holder.scrollTop = scroll;
	renderRequest();
}

// The last part of the address, and its host.
function nameCell(r) {
	const cell = make("td");
	cell.title = r.url;
	let url;
	try { url = new URL(r.url); } catch (e) { url = null; }
	if (url)
		cell.append((url.pathname.split("/").filter(Boolean).pop() || "/") + url.search, make("span", "host", url.host));
	else
		cell.textContent = r.url;
	return cell;
}

// A request's time as a bar, against the longest shown; a WebSocket's message count.
function barCell(r, longest) {
	const cell = make("td");
	if (!isSocket(r)) {
		const bar = make("div", "bar");
		bar.style.width = ((r.duration || 0) / longest * 100) + "%";
		cell.append(bar);
	} else if (r.messages)
		cell.textContent = r.messages + " message" + (r.messages === 1 ? "" : "s");
	return cell;
}

function renderRequest() {
	const r = net.requests.get(net.selected);
	const details = $("request");
	if (!r)
		return;
	// Redrawn as requests change: stay where the reader is. A WebSocket's message list follows
	// new messages while it is scrolled to its end.
	const pane = details.parentElement;
	const scroll = pane.scrollTop;
	const list = details.querySelector(".message-list");
	net.list = list && list.dataset.key === net.selected
		? { follow: list.scrollTop + list.clientHeight >= list.scrollHeight - 4, top: list.scrollTop } : null;

	const views = isSocket(r) ? [["headers", "Headers"], ["messages", "Messages" + (r.messages ? " (" + r.messages + ")" : "")]]
		: [["headers", "Headers"], ["request", "Request"], ["response", "Response"]];
	if (!views.some(([view]) => view === net.view))
		net.view = "headers";
	const tabs = make("div", "subtabs");
	for (const [view, label] of views) {
		const b = make("button", null, label);
		b.setAttribute("aria-selected", net.view === view);
		b.addEventListener("click", () => { net.view = view; renderRequest(); });
		tabs.append(b);
	}
	const where = make("div", "where", r.url);
	where.style.wordBreak = "break-all";
	details.replaceChildren(make("h2", null, r.method + " " + statusText(r)), where, tabs);
	(isSocket(r) ? renderSocket : renderHttp)(r, details);
	pane.scrollTop = scroll;
}

// A request's or message's body, indented if it is JSON.
function bodyOf(value, empty) {
	if (value == null || value === "")
		return none(empty);
	let shown = value;
	try { shown = JSON.stringify(JSON.parse(value), null, 2); } catch (e) { }
	return make("pre", null, shown);
}

function requestHeaders(r) {
	const headers = Object.entries(r.requestHeaders || {});
	return [make("h4", null, "Request headers"), headers.length ? pairs(headers) : none("None set by the app.")];
}

function renderHttp(r, details) {
	if (net.view === "request")
		details.append(bodyOf(r.requestBody, "No body."));
	else if (net.view === "response")
		details.append(bodyOf(r.responseBody, r.status == null ? "Not answered yet." : "No body."));
	else {
		const response = headerPairs(r.responseHeaders);
		details.append(make("h4", null, "General"),
			pairs([["Address", r.url], ["Method", r.method], ["Status", r.status == null ? "pending" : (r.failed ? "failed (no answer)" : r.status + " " + (r.statusText || ""))],
				["Started", r.started ? new Date(r.started).toLocaleTimeString() : "–"], ["Time", r.duration == null ? "–" : r.duration + " ms"], ["Size", bytes(r.size)]]),
			make("h4", null, "Response headers"),
			response.length ? pairs(response) : none(r.status == null ? "Not answered yet." : "None."),
			...requestHeaders(r));
	}
}

function renderSocket(r, details) {
	if (net.view === "headers") {
		const status = r.failed ? "failed: " + (r.statusText || "") : r.closed ? "closed" : r.status === 101 ? "101 Switching Protocols (open)" : "connecting";
		details.append(make("h4", null, "General"),
			pairs([["Address", r.url], ["Status", status],
				["Started", r.started ? new Date(r.started).toLocaleTimeString() + (r.late ? " (seen first then; it opened before this page)" : "") : "–"],
				["Open for", r.duration == null ? (r.status === 101 ? "still open" : "–") : seconds(r.duration)],
				["Messages", String(r.messages || 0)], ["Size", bytes(r.size)]]),
			...requestHeaders(r));
		return;
	}
	const list = r.messageList || [];
	if (!list.length) {
		details.append(none(r.status === 101 || r.closed ? "No messages yet." : "Not open yet."));
		return;
	}
	if (r.messages > list.length)
		details.append(none(`The latest ${list.length} of ${r.messages} messages.`));
	const table = make("table", "messages");
	table.append(colgroup(["2.8em", "auto", "5.5em", "6.5em"]));
	const rows = table.createTBody();
	const first = r.messages - list.length;
	list.forEach((m, i) => {
		const n = first + i;
		const row = rows.insertRow();
		if (net.message === n)
			row.className = "selected";
		const way = make("td", null, m.out ? "↑" : "↓");
		way.title = m.out ? "Sent" : "Received";
		const content = make("td", null, m.text);
		content.title = m.text.length > 300 ? m.text.substring(0, 300) + "…" : m.text;
		row.append(way, content, make("td", "num", bytes(m.size)), make("td", "num", "+" + seconds(m.t)));
		row.addEventListener("click", () => { net.message = net.message === n ? null : n; renderRequest(); });
	});
	const box = make("div", "message-list");
	box.dataset.key = net.selected;
	box.append(table);
	details.append(box);
	box.scrollTop = !net.list || net.list.follow ? box.scrollHeight : net.list.top;
	const chosen = net.message != null ? list[net.message - first] : null;
	if (chosen && !chosen.binary)
		details.append(make("h4", null, (chosen.out ? "Sent" : "Received") + " at +" + seconds(chosen.t)), bodyOf(chosen.text, "Empty."));
}

$("filter").addEventListener("input", () => renderRequests());
$("failed-only").addEventListener("click", e => {
	net.failedOnly = !net.failedOnly;
	e.target.setAttribute("aria-pressed", net.failedOnly);
	renderRequests();
});
$("clear").addEventListener("click", async () => {
	await post("/network/clear");
	net.selected = null;
	$("request").replaceChildren(none("Cleared."));
});
