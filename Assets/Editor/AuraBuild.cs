using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class AuraBuild
{
    [MenuItem("KlakNDI/Build AURA Receiver APK")]
    public static void Build()
    {
        const string path = "Build/AuraReceiver.apk";
        var target = NamedBuildTarget.Android;
        var settings = new SerializedObject(
            AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
        var custom = settings.FindProperty("overrideDefaultApplicationIdentifier").boolValue;
        var id = PlayerSettings.GetApplicationIdentifier(target);
        var name = PlayerSettings.productName;
        var bundle = EditorUserBuildSettings.buildAppBundle;
        try
        {
            PlayerSettings.productName = "AURA Receiver";
            PlayerSettings.SetApplicationIdentifier(target, "com.nexion.klakndi.auratest");
            EditorUserBuildSettings.buildAppBundle = false;
            var report = BuildPipeline.BuildPlayer(new[] { "Assets/AuraReceiver.unity" },
                path, BuildTarget.Android, BuildOptions.None);
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("AURA Receiver build failed");
            Debug.Log("AURA APK built: " + path);
        }
        finally
        {
            EditorUserBuildSettings.buildAppBundle = bundle;
            PlayerSettings.productName = name;
            PlayerSettings.SetApplicationIdentifier(target, id);
            settings.Update();
            settings.FindProperty("overrideDefaultApplicationIdentifier").boolValue = custom;
            settings.ApplyModifiedPropertiesWithoutUndo();
            settings.Dispose();
        }
    }
}
