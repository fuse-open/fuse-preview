using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Fuse.Preview.Launch
{
	// An unnamed, non-inheritable Windows job. Closing its last handle ends the
	// processes assigned to it, including when the OS closes the host's handles.
	static class WindowsJob
	{
		const int JobObjectExtendedLimitInformation = 9;
		const uint KillOnJobClose = 0x2000;

		public static SafeFileHandle Create()
		{
			var job = CreateJobObject(IntPtr.Zero, null);
			var limits = new ExtendedLimits { LimitFlags = KillOnJobClose };
			if (job.IsInvalid || !SetInformationJobObject(job, JobObjectExtendedLimitInformation,
				ref limits, Marshal.SizeOf<ExtendedLimits>()))
			{
				var error = new Win32Exception(Marshal.GetLastWin32Error());
				job.Dispose();
				throw error;
			}
			return job;
		}

		public static void Add(SafeFileHandle job, SafeProcessHandle process)
		{
			if (!AssignProcessToJobObject(job, process))
				throw new Win32Exception(Marshal.GetLastWin32Error());
		}

		// JOBOBJECT_EXTENDED_LIMIT_INFORMATION from winnt.h. SIZE_T and ULONG_PTR
		// are pointer-sized, including on a 32-bit host.
		[StructLayout(LayoutKind.Sequential)]
		struct ExtendedLimits
		{
			public long ProcessTime, JobTime;
			public uint LimitFlags;
			public UIntPtr MinWorkingSet, MaxWorkingSet;
			public uint ActiveProcesses;
			public UIntPtr Affinity;
			public uint PriorityClass, SchedulingClass;
			public ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
			public UIntPtr ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
		}

		[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
		static extern SafeFileHandle CreateJobObject(IntPtr attributes, string name);

		[DllImport("kernel32.dll", SetLastError = true)]
		static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref ExtendedLimits limits, int size);

		[DllImport("kernel32.dll", SetLastError = true)]
		static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
	}
}
