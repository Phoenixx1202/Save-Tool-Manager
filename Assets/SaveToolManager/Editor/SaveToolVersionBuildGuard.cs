using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
namespace SaveToolManager.Editor
{
    public sealed class SaveToolVersionBuildGuard : IPreprocessBuildWithReport
    {
        public int callbackOrder=>0;
        public void OnPreprocessBuild(BuildReport report)
        {
            System.Version app,package;
            string content=(string)JObject.Parse(File.ReadAllText("param.json"))["contentVersion"];
            if(!SaveToolReleases.TryVersion(PlayerSettings.bundleVersion,out app)||!SaveToolReleases.TryVersion(content,out package)||app!=package)
                throw new BuildFailedException("Release check requires matching application and param.json contentVersion values (for example 1.001.000 / 01.001.000).");
        }
    }
}
