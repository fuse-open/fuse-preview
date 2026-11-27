using Uno;
using Outracks.Simulator.Client;

namespace Outracks.Simulator
{
	public partial class DeveloperMenu
	{
		protected override void OnRooted()
		{
			base.OnRooted();
			AppInfo.Value = ProjectName(Context.Project) + " on " + DeviceInfo.Name;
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
			Outracks.Simulator.Client.Application.Instance.RestartApp();
		}

		void GoBack(object sender, Uno.EventArgs args)
		{
			Outracks.Simulator.Client.Application.Instance.CloseDeveloperMenu();
			Fuse.Input.Keyboard.EmulateBackButtonTap();
		}

		void Close(object sender, Uno.EventArgs args)
		{
			Outracks.Simulator.Client.Application.Instance.CloseDeveloperMenu();
		}
	}
}
