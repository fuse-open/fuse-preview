// The demo app for fuse-preview's README: a café menu loaded with fetch from a local server
// (server/, see README.md), so the dashboard's Network tab has requests to show.
var Observable = require("FuseJS/Observable");

// The iOS simulator reaches this machine as 127.0.0.1; the Android emulator as 10.0.2.2.
var server = "http://127.0.0.1:8099/";

var status = Observable("Loading the menu…");
var all = [];
var menu = Observable();
var count = Observable(0);
var sum = Observable(0);

var categories = Observable("Coffee", "Tea", "All").map(function(name) {
	var category = { name: name, selected: Observable(name === "Coffee") };
	category.choose = function() {
		categories.forEach(function(c) { c.selected.value = c === category; });
		show(name);
	};
	return category;
});

function show(name) {
	menu.replaceAll(all.filter(function(item) {
		return name === "All" || (name === "Tea") === item.tea;
	}));
}

fetch(server + "menu.json")
	.then(function(response) { return response.json(); })
	.then(function(items) {
		all = items.map(function(item) {
			return {
				name: item.name,
				note: item.note,
				priceText: "$" + item.price.toFixed(2),
				image: server + "img/" + item.image + ".png",
				tea: item.image === "matcha",
				add: function() {
					count.value = count.value + 1;
					sum.value = sum.value + item.price;
					console.log("Added " + item.name);
				}
			};
		});
		status.value = "";
		show("Coffee");
	})
	.catch(function(e) {
		status.value = "Start the menu server: python3 -m http.server 8099 -d server";
		console.log("Could not load the menu: " + e);
	});

module.exports = {
	status: status,
	statusVisibility: status.map(function(s) { return s ? "Visible" : "Collapsed"; }),
	categories: categories,
	menu: menu,
	orderText: count.map(function(n) { return n === 0 ? "Your order is empty" : "View order · " + n + (n === 1 ? " item" : " items"); }),
	total: sum.map(function(s) { return "$" + s.toFixed(2); })
};
