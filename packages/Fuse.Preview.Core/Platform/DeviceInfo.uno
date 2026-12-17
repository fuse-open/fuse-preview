using System;
using Uno;
using Uno.Compiler.ExportTargetInterop;
using Uno.IO;
using Uno.Net;
using Uno.Collections;
using Fuse;
using Uno.Diagnostics;
using Fuse.Controls;
using Fuse.Elements;

namespace Outracks.Simulator.Client
{
	[ForeignInclude(Language.Java, "android.os.Build", "android.provider.Settings")]
	[ForeignInclude(Language.ObjC, "UIKit/UIKit.h")]
	public extern(Android || iOS) static class DeviceInfo
	{
		public static string Name { get { return GetName(); }}

		public static string GUID { get { return GetGUID(); }}

		[Foreign(Language.ObjC)]
		public static extern(iOS) string GetName()
		@{
			return [[UIDevice currentDevice] name];
		@}

		[Foreign(Language.ObjC)]
		public static extern(iOS) string GetGUID()
		@{
			return [[[UIDevice currentDevice] identifierForVendor] UUIDString];
		@}

		[Foreign(Language.Java)]
		public static extern(Android) string GetName()
		@{
			return Build.MODEL;
		@}
		
		// Build.SERIAL is "unknown" from Android 8, so every device would look the same. ANDROID_ID
		// is unique per device (and per app signing key from Android 8).
		[Foreign(Language.Java)]
		public static extern(Android) string GetGUID()
		@{
			String id = Settings.Secure.getString(com.fuse.Activity.getRootActivity().getContentResolver(), Settings.Secure.ANDROID_ID);
			return id != null ? id : Build.MODEL;
		@}
	}

	public extern(!(Android || iOS)) static class DeviceInfo
	{
		public static readonly string Name = defined(DOTNET) ? "Windows desktop" : "";
		public static readonly string GUID = "00000000-0000-0000-0000-000000000000";
	}
}
