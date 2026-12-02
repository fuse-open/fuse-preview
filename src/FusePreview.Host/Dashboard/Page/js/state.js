// What the page knows of the apps, shared by its tabs.

export const KEEP = 900;          // samples an app keeps (15 minutes at one a second), and seconds of events
const SLOTS = 8;

export const state = { apps: new Map(), events: [], since: -1, log: 0, now: 0, paused: false, window: 300,
	tab: "performance", design: false, selected: null, first: true };

// An app's color, by the order it connected in.
export function color(app) { return `var(--s${(app.slot % SLOTS) + 1})`; }
