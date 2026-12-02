using Uno;
using Uno.Collections;
using Fuse;
using Fuse.Controls;
using Fuse.Elements;
using Fuse.Gestures;
using Outracks.Simulator.Client;
using Outracks.Simulator.Protocol;

namespace Outracks.Simulator
{
	public partial class DeveloperMenu
	{
		// Text that is less important: notes, hidden elements.
		static readonly float4 DimColor = float4(0.6f, 0.64f, 0.68f, 1);

		readonly List<SwitchRow> _switches = new List<SwitchRow>();

		protected override void OnRooted()
		{
			base.OnRooted();
			AppInfo.Value = ProjectName(Context.Project) + " on " + DeviceInfo.Name;
			if (_switches.Count == 0)
				AddSwitches();
			Refresh();
			ShowPage(MainPage, "Fuse Preview");
		}

		// Context.Project is the path of the .unoproj.
		static string ProjectName(string path)
		{
			if (path == null)
				return "";

			var name = path.Substring(path.LastIndexOf('/') + 1);
			return name.EndsWith(".unoproj") ? name.Substring(0, name.Length - ".unoproj".Length) : name;
		}

		void Restart(object sender, Uno.EventArgs args)
		{
			Client.Application.Instance.RestartApp();
		}

		void GoBack(object sender, Uno.EventArgs args)
		{
			Client.Application.Instance.CloseDeveloperMenu();
			Fuse.Input.Keyboard.EmulateBackButtonTap();
		}

		void Close(object sender, Uno.EventArgs args)
		{
			Client.Application.Instance.CloseDeveloperMenu();
		}

		void ShowMain(object sender, Uno.EventArgs args)
		{
			ShowPage(MainPage, "Fuse Preview");
		}

		void ShowPage(Visual page, string title)
		{
			MainPage.Visibility = page == MainPage ? Visibility.Visible : Visibility.Collapsed;
			ElementsPage.Visibility = page == ElementsPage ? Visibility.Visible : Visibility.Collapsed;
			ConsolePage.Visibility = page == ConsolePage ? Visibility.Visible : Visibility.Collapsed;
			BackButtonOfPage.Visibility = page == MainPage ? Visibility.Collapsed : Visibility.Visible;
			Title.Value = title;
			Scroll.ScrollPosition = float2(0);
		}

		// The switches ------------------------------------------------------------------------

		void AddSwitches()
		{
			AddSwitch(PreviewCommand.Design, "Design mode", "The app ignores touches; tap an element to show its line in the editor.");
			AddSwitch(PreviewCommand.Bounds, "Layout bounds", "Every element outlined.");
			AddSwitch(PreviewCommand.Performance, "Frame rate counter", "Frames per second, at the top right.");
			AddSwitch(PreviewCommand.Triggers, "Trigger log", "Triggers turning on and off, in the fuse-preview terminal.");
			AddSwitch(PreviewCommand.Network, "Network log", "Each request when it finishes, in the fuse-preview terminal.");
		}

		void AddSwitch(string name, string label, string note)
		{
			var row = new SwitchRow(this, name, label, note);
			_switches.Add(row);
			Switches.Children.Add(row);
		}

		// Shows whether each is on; called whenever one changes, from here or from fuse-preview.
		public void Refresh()
		{
			foreach (var row in _switches)
				row.Show(IsOn(row.Command));
		}

		static bool IsOn(string command)
		{
			var app = Client.Application.Instance;
			return command == PreviewCommand.Design ? app.DesignMode : app.IsToolOn(command);
		}

		internal void Toggle(SwitchRow row)
		{
			var app = Client.Application.Instance;
			var on = !IsOn(row.Command);
			if (row.Command == PreviewCommand.Design && on && !app.IsConnected)
			{
				row.Note.Value = "Design mode needs the app to be connected to fuse-preview.";
				return;
			}
			app.SwitchFromMenu(row.Command, on);
			Refresh();
		}

		internal sealed class SwitchRow : Panel
		{
			readonly DeveloperMenu _menu;
			readonly Rectangle _track = new Rectangle();
			readonly Circle _knob = new Circle();
			public readonly Text Note = new Text();
			readonly string _note;

			public SwitchRow(DeveloperMenu menu, string name, string label, string note)
			{
				_menu = menu;
				Command = name;
				_note = note;
				HitTestMode = HitTestMode.LocalBounds;
				Padding = float4(2, 6, 2, 6);

				var pill = new Panel();
				pill.Width = 46;
				pill.Height = 28;
				pill.Alignment = Alignment.CenterRight;
				_track.CornerRadius = float4(14);
				_knob.Width = 22;
				_knob.Height = 22;
				_knob.Margin = float4(3);
				_knob.Color = float4(1);
				pill.Children.Add(_knob);
				pill.Children.Add(_track);
				Children.Add(pill);

				var texts = new StackPanel();
				texts.Margin = float4(0, 0, 58, 0);
				texts.ItemSpacing = 1;
				var title = new Text();
				title.Value = label;
				title.FontSize = 15;
				title.Color = float4(1);
				Note.FontSize = 12;
				Note.Color = DimColor;
				Note.TextWrapping = TextWrapping.Wrap;
				texts.Children.Add(title);
				texts.Children.Add(Note);
				Children.Add(texts);

				Fuse.Gestures.Clicked.AddHandler(this, OnClicked);
			}

			// PreviewCommand.Design, .Bounds...
			public string Command { get; private set; }

			public void Show(bool on)
			{
				Note.Value = _note;
				_track.Color = on ? float4(0.18f, 0.5f, 0.93f, 1) : float4(0.26f, 0.29f, 0.33f, 1);
				_knob.Alignment = on ? Alignment.CenterRight : Alignment.CenterLeft;
			}

			void OnClicked(object sender, ClickedArgs args)
			{
				_menu.Toggle(this);
			}
		}

		// Performance -------------------------------------------------------------------------

		void MeasureStats(object sender, Uno.EventArgs args)
		{
			StatsText.Visibility = Visibility.Visible;
			StatsText.Value = "Measuring for 2 seconds; use the app meanwhile to measure it at work…";
			AppQueries.AskHere(AppQuery.Stats, "", OnStats);
		}

		void OnStats(bool succeeded, string json)
		{
			if (!succeeded)
			{
				StatsText.Value = json;
				return;
			}
			StatsText.Value = Field(json, "frames") + " frames in " + Field(json, "seconds") + " s: " + Field(json, "fps") + " fps\n"
				+ "Frame time: " + Field(json, "average") + " ms on average, " + Field(json, "longest") + " ms at most\n"
				+ "Frames over 33 ms: " + Field(json, "slow") + "\n"
				+ "Elements: " + Field(json, "elements") + ", " + Field(json, "visible") + " visible\n"
				+ "(This menu is drawn too; close it and use 'fuse-preview stats' to leave it out.)";
		}

		// A number in the stats' flat JSON.
		static string Field(string json, string name)
		{
			var key = "\"" + name + "\":";
			var start = json.IndexOf(key);
			if (start < 0)
				return "?";
			start += key.Length;
			var end = start;
			while (end < json.Length && json[end] != ',' && json[end] != '}')
				end++;
			return json.Substring(start, end - start);
		}

		// Elements ----------------------------------------------------------------------------

		Node _element;
		const int MaxChildren = 200;

		void ShowElements(object sender, Uno.EventArgs args)
		{
			ShowElement(AppQueries.Root);
		}

		void ShowParent(object sender, Uno.EventArgs args)
		{
			if (_element != null && _element.Parent != null && _element != AppQueries.Root)
				ShowElement(_element.Parent);
		}

		void RefreshElement(object sender, Uno.EventArgs args)
		{
			ShowElement(_element);
		}

		// The app's root when the element is gone, e.g. after a reload.
		internal void ShowElement(Node node)
		{
			var root = AppQueries.Root;
			if (node == null || !node.IsRootingCompleted || !IsInApp(node, root))
				node = root;
			_element = node;

			ShowPage(ElementsPage, node == null ? "Elements" : AppQueries.Describe(node));
			ChildList.Children.Clear();
			if (node == null)
			{
				ElementPath.Value = "The app is not running yet.";
				ParentButton.Visibility = Visibility.Collapsed;
				PropertiesText.Value = "";
				DataText.Value = "";
				return;
			}

			ElementPath.Value = PathOf(node, root);
			ParentButton.Visibility = node == root ? Visibility.Collapsed : Visibility.Visible;

			var visual = node as Visual;
			var count = 0;
			if (visual != null)
				for (var child = visual.FirstChild<Node>(); child != null; child = child.NextSibling<Node>())
				{
					if (count++ == MaxChildren)
					{
						var more = new Text();
						more.Value = "…and more";
						more.FontSize = 12;
						more.Color = DimColor;
						ChildList.Children.Add(more);
						break;
					}
					ChildList.Children.Add(new ChildRow(this, child));
				}
			ChildrenSection.Value = count == 0 ? "NO CHILDREN" : "CHILDREN";

			var properties = AppQueries.Properties(node);
			var text = "";
			for (var i = 0; i < properties.Count; i += 2)
				text += (i > 0 ? "\n" : "") + properties[i] + ": " + properties[i + 1];
			PropertiesText.Value = text.Length > 0 ? text : "None that the preview shows.";

			var data = AppQueries.Data(node);
			text = "";
			for (var i = 0; i < data.Count; i += 2)
				text += (i > 0 ? "\n\n" : "") + "From " + data[i] + ":\n" + data[i + 1];
			DataSection.Visibility = data.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
			DataText.Visibility = DataSection.Visibility;
			DataText.Value = text;
		}

		static bool IsInApp(Node node, Node root)
		{
			for (var n = node; n != null; n = n.Parent)
				if (n == root)
					return true;
			return false;
		}

		// "App › ClientPanel › StackPanel".
		static string PathOf(Node node, Node root)
		{
			var path = "";
			for (var n = node; n != null; n = n.Parent)
			{
				var name = AppQueries.NameOf(n);
				path = AppQueries.TypeName(n) + (name != null ? " #" + name : "") + (path.Length > 0 ? " › " + path : "");
				if (n == root)
					break;
			}
			return path;
		}

		sealed class ChildRow : Panel
		{
			readonly DeveloperMenu _menu;
			readonly Node _node;

			public ChildRow(DeveloperMenu menu, Node node)
			{
				_menu = menu;
				_node = node;
				HitTestMode = HitTestMode.LocalBounds;
				Padding = float4(10, 7, 10, 7);

				var background = new Rectangle();
				background.Layer = Layer.Background;
				background.CornerRadius = float4(8);
				background.Color = float4(0.21f, 0.24f, 0.27f, 1);
				Children.Add(background);

				var visual = node as Visual;
				var element = node as Element;
				var text = new Text();
				text.Value = AppQueries.Describe(node)
					+ (element != null ? "   " + AppQueries.Number(element.ActualSize.X) + " × " + AppQueries.Number(element.ActualSize.Y) : "")
					+ (visual != null && !visual.IsVisible ? "   hidden" : "")
					+ (visual != null && visual.FirstChild<Node>() != null ? "  ›" : "");
				text.FontSize = 13;
				text.Color = visual != null && visual.IsVisible ? float4(1) : DimColor;
				text.TextWrapping = TextWrapping.Wrap;
				Children.Add(text);

				Fuse.Gestures.Clicked.AddHandler(this, OnClicked);
			}

			void OnClicked(object sender, ClickedArgs args)
			{
				_menu.ShowElement(_node);
			}
		}

		// JavaScript console ------------------------------------------------------------------

		const int MaxConsoleLength = 8000;

		void ShowConsole(object sender, Uno.EventArgs args)
		{
			ShowPage(ConsolePage, "JavaScript console");
		}

		void RunCode(object sender, Uno.EventArgs args)
		{
			var code = Code.Value;
			if (code == null || code.Trim().Length == 0)
				return;
			Code.Value = "";
			AppQueries.AskHere(AppQuery.JavaScript, code, new ConsoleRun(this, code).OnResult);
		}

		sealed class ConsoleRun
		{
			readonly DeveloperMenu _menu;
			readonly string _code;

			public ConsoleRun(DeveloperMenu menu, string code)
			{
				_menu = menu;
				_code = code;
			}

			public void OnResult(bool succeeded, string result)
			{
				_menu.Show(_code, succeeded ? result : "Error: " + result);
			}
		}

		void Show(string code, string result)
		{
			// Newest first, under the input.
			var text = "> " + code + "\n" + result;
			ConsoleText.Value = ConsoleText.Value != null && ConsoleText.Value.Length > 0 ? text + "\n\n" + ConsoleText.Value : text;
			if (ConsoleText.Value.Length > MaxConsoleLength)
				ConsoleText.Value = ConsoleText.Value.Substring(0, MaxConsoleLength) + "\n…";
		}

		void ClearConsole(object sender, Uno.EventArgs args)
		{
			ConsoleText.Value = "";
		}
	}
}
