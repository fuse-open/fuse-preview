using Uno;
using Uno.Compiler.ExportTargetInterop;

namespace Outracks.Simulator.Client
{
	// How much memory the app uses, in megabytes, -1 where the platform does not tell: on iOS
	// its footprint (what Xcode's memory gauge shows), on Android and Windows its resident memory.
	static class AppMemory
	{
		public static double Megabytes
		{
			get
			{
				if defined(iOS)
					return AppMemoryIOS.Footprint();
				else if defined(Android)
					return Resident();
				else if defined(DOTNET)
					return DotNetEnvironment.WorkingSet / 1048576.0;
				else
					return -1;
			}
		}

		// The pages /proc/self/statm says are resident, times the page size.
		[Foreign(Language.Java)]
		static extern(Android) double Resident()
		@{
			try {
				java.io.BufferedReader statm = new java.io.BufferedReader(new java.io.FileReader("/proc/self/statm"));
				String[] pages = statm.readLine().trim().split("\\s+");
				statm.close();
				long pageSize = android.system.Os.sysconf(android.system.OsConstants._SC_PAGESIZE);
				return Long.parseLong(pages[1]) * pageSize / 1048576.0;
			} catch (Exception e) {
				return -1;
			}
		@}
	}

	[DotNetType("System.Environment")]
	extern(DOTNET) static class DotNetEnvironment
	{
		public static extern long WorkingSet { get; }
	}

	[Require("source.include", "mach/mach.h")]
	extern(iOS) static class AppMemoryIOS
	{
		[Foreign(Language.ObjC)]
		public static double Footprint()
		@{
			task_vm_info_data_t info;
			mach_msg_type_number_t count = TASK_VM_INFO_COUNT;
			if (task_info(mach_task_self(), TASK_VM_INFO, (task_info_t)&info, &count) != KERN_SUCCESS)
				return -1;
			return info.phys_footprint / 1048576.0;
		@}
	}
}
