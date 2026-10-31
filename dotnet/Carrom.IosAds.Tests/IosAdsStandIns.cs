// What the iOS ads files need of Unity beyond the account tests' stand-ins:
// where the project's Assets folder is, so the tests read the repository's
// files as they do inside the editor.
using System;
using System.IO;

namespace UnityEngine
{
    public static class Application
    {
        /// <summary>unity/Assets of the checkout these tests were built from.</summary>
        public static string dataPath
        {
            get
            {
                for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
                {
                    string assets = Path.Combine(dir.FullName, "unity", "Assets");
                    if (Directory.Exists(Path.Combine(assets, "Carrom"))) return assets;
                }
                throw new DirectoryNotFoundException("no unity/Assets above " + AppContext.BaseDirectory);
            }
        }
    }
}
