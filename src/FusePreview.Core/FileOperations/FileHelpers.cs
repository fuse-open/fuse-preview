using System.IO;

namespace Outracks
{
    public static class FileHelpers
    {

        public static string ToUnixPath(this string str)
        {
            return str.Replace('\\', '/');
        }
    }
}