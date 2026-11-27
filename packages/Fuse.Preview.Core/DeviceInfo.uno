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
	[ForeignInclude(Language.Java, "android.os.Build")]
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
		
		[Foreign(Language.Java)]
		public static extern(Android) string GetGUID()
		@{
			return Build.SERIAL;
		@}
	}

	public extern(!(Android || iOS)) static class DeviceInfo
	{
		public static readonly string Name = "";
		public static readonly string GUID = "00000000-0000-0000-0000-000000000000";
	}
}
