// Log: the lines fuse-preview prints, with the build's own lines hidden unless asked for.

import { $, make } from "./dom.js";

const LOG_LINES = 400;
// What builds print that is rarely wanted: a line per library, and compiler warnings (whose
// text can wrap onto the next line).
const BUILD_NOISE = /^Building \d+\/\d+: |: warning: |^ld: warning: |^warning: |\[-W[\w-]+\]$|^\s+at Uno\.Build/;

export function appendLog(lines) {
	if (!lines.length)
		return;
	const log = $("log");
	const atBottom = log.scrollTop + log.clientHeight >= log.scrollHeight - 4;
	for (const line of lines) {
		const error = /^App: (Error|InternalError)|error:|The UX did not compile|failed/i.test(line);
		log.append(make("span", error ? "error" : BUILD_NOISE.test(line) ? "build" : null, line + (error ? "" : "\n")));
	}
	while (log.childNodes.length > LOG_LINES)
		log.removeChild(log.firstChild);
	if (atBottom)
		log.scrollTop = log.scrollHeight;
}

$("build").addEventListener("change", e => $("log").classList.toggle("with-build", e.target.checked));
