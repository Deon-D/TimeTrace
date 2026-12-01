using System;
using System.IO;

namespace TimeTrace
{
    internal static class AppPaths
    {
        public static string ResolveDataDirectory(string applicationDirectory, string[] args)
        {
            string directory = Path.GetFullPath(Path.Combine(applicationDirectory, "Data"));
            // v1.8-v1.10 updaters restart with this argument. It may name only
            // our fixed Data folder, never an arbitrary external directory.
            if (args == null || (args.Length != 0 && !(args.Length == 2 && args[0] == "--data-dir" &&
                String.Equals(Path.GetFullPath(args[1]).TrimEnd(Path.DirectorySeparatorChar),
                    directory.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))))
                throw new ArgumentException("离线版只使用程序目录下的 Data 文件夹，不支持外部数据目录或其他启动参数。");
            return directory;
        }
    }
}
