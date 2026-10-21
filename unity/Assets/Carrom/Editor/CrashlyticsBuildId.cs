// The Crashlytics build id of a release: what the Crashlytics Gradle plugin
// would generate, which this build does not use (Telemetry.androidlib/
// build.gradle says why). Crashlytics files a build's R8 mapping under the
// id, and refuses to start when the app carries none, so:
//
//   - Telemetry.androidlib/res/values/crashlytics.xml holds a fixed default,
//     which keeps every build starting whatever happens here;
//   - a release build overrides it from the launcher module (an app's own
//     resources win over its libraries') with a fresh id, which BuildScript
//     also writes next to the bundle for tool/crashlytics_upload.sh.
//
// OnModifyAndroidProjectFiles may run outside the editor's process, so the id
// travels through the context's data rather than a static.
using UnityEditor.Android;

namespace Carrom.Editor
{
    public class CrashlyticsBuildId : AndroidProjectFilesModifier
    {
        /// <summary>Where the override goes in Unity's Gradle project.</summary>
        public const string ResourcePath = "launcher/src/main/res/values/crashlytics_build_id.xml";
        /// <summary>The library's own default (crashlytics.xml), used when no release id is pending.</summary>
        public const string DefaultId = "carrom-guys-unversioned";
        const string DataKey = "carrom.crashlytics_mapping_file_id";

        /// <summary>The id the next build carries (BuildScript.AndroidRelease sets it); null for the default.</summary>
        public static string Pending;

        public override AndroidProjectFilesModifierContext Setup()
        {
            var context = new AndroidProjectFilesModifierContext();
            context.Outputs.AddFileWithContents(ResourcePath);
            context.SetData(DataKey, string.IsNullOrEmpty(Pending) ? DefaultId : Pending);
            return context;
        }

        public override void OnModifyAndroidProjectFiles(AndroidProjectFiles projectFiles)
        {
            string id = projectFiles.GetData(DataKey);
            projectFiles.SetFileContents(ResourcePath, Xml(string.IsNullOrEmpty(id) ? DefaultId : id));
        }

        /// <summary>The resource file, as the firebase CLI's --resource-file reads it too.</summary>
        public static string Xml(string id) =>
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<resources xmlns:tools=\"http://schemas.android.com/tools\">\n" +
            $"    <string name=\"com.google.firebase.crashlytics.mapping_file_id\" translatable=\"false\" tools:ignore=\"UnusedResources,TypographyDashes\">{id}</string>\n" +
            "</resources>\n";
    }
}
