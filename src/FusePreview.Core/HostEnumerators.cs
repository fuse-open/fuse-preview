namespace Outracks.Simulator
{
	// C# requires IEnumerable<T> to implement the non-generic IEnumerable too; Uno has no
	// non-generic IEnumerable, so the shared ImmutableList.cs cannot declare this.
	public partial class ImmutableList<T>
	{
		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
		{
			return GetEnumerator();
		}
	}
}
