using System;

namespace Outracks
{
	public interface IReport
	{
		void Exception(object o, Exception e, ReportTo destination = ReportTo.Log);
		void Warn(object o, ReportTo destination = ReportTo.Log);
	}
}