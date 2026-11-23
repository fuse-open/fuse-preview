// The Studio-era preview code used Uno.Build.Packages, which no longer ships
// with uno. This keeps the ported service compiling; the package-reference
// reporting it feeds is not needed for a first preview run.
namespace Uno.Build.Packages
{
	public class PackageReference
	{
		public string Name { get; private set; }

		public static PackageReference FromString(string name)
		{
			return new PackageReference { Name = name };
		}
	}
}
