using Outracks;
using Outracks.Simulator;

namespace Fuse.Preview
{
	public enum BuildIssueType
	{
		FatalError,
		Error,
		Warning,
		Message,
	}

	// An error or warning from uno's build or from compiling the UX.
	public sealed class BuildIssueDetected
	{
		public BuildIssueType Severity { get; }
		public string Message { get; }
		public Optional<SourceReference> Source { get; }

		public BuildIssueDetected(BuildIssueType severity, string message, Optional<SourceReference> source)
		{
			Severity = severity;
			Message = message;
			Source = source;
		}
	}
}
