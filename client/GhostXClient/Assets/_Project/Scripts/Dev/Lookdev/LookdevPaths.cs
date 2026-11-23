using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using GhostX.Rendering;
using UnityEngine;

namespace GhostX.Lookdev
{
    /// <summary>룩뎁 파일 위치. 에디터에서는 리포 안(커밋 가능), 개발 빌드에서는 persistentDataPath.</summary>
    public static class LookdevPaths
    {
        /// <summary>Unity 프로젝트 폴더 (client/GhostXClient)</summary>
        public static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

        /// <summary>리포 루트 (client/GhostXClient/../..)</summary>
        public static string RepoRoot => Path.GetFullPath(Path.Combine(ProjectRoot, "..", ".."));

        /// <summary>확정 프로파일: 리포 루트 data/render_profile.json</summary>
        public static string RepoProfileJson => Path.Combine(RepoRoot, "data", "render_profile.json");

        /// <summary>게임이 읽는 복사본: StreamingAssets/data/render_profile.json</summary>
        public static string StreamingProfileJson =>
            Path.Combine(Application.streamingAssetsPath, RenderProfileApplier.StreamingJsonRelativePath);

        /// <summary>프리셋 폴더: 에디터 = 리포 data/render_presets, 빌드 = persistentDataPath/render_presets</summary>
        public static string PresetDir => Application.isEditor
            ? Path.Combine(RepoRoot, "data", "render_presets")
            : Path.Combine(Application.persistentDataPath, "render_presets");

        /// <summary>스크린샷 폴더: 에디터 = client/GhostXClient/Screenshots/Lookdev (gitignore), 빌드 = persistentDataPath</summary>
        public static string ScreenshotDir => Application.isEditor
            ? Path.Combine(ProjectRoot, "Screenshots", "Lookdev")
            : Path.Combine(Application.persistentDataPath, "Screenshots", "Lookdev");

        public static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "preset";
            var sb = new StringBuilder(name.Length);
            var bad = Path.GetInvalidFileNameChars();
            foreach (var ch in name.Trim()) sb.Append(Array.IndexOf(bad, ch) >= 0 ? '_' : ch);
            return sb.ToString();
        }
    }

    /// <summary>프리셋 = 이름 붙은 RenderProfileData JSON. 내장 2종(원작풍+, 원작 재현) + 폴더의 파일들.</summary>
    public static class LookdevPresetStore
    {
        public static List<string> ListNames()
        {
            var names = new List<string> { RenderProfileData.StandardName, RenderProfileData.Original2010Name };
            try
            {
                if (Directory.Exists(LookdevPaths.PresetDir))
                {
                    foreach (var f in Directory.GetFiles(LookdevPaths.PresetDir, "*.json"))
                    {
                        var n = Path.GetFileNameWithoutExtension(f);
                        if (!names.Contains(n)) names.Add(n);
                    }
                }
            }
            catch (Exception e) { Debug.LogWarning($"[Lookdev] 프리셋 목록 실패: {e.Message}"); }
            return names;
        }

        /// <summary>폴더에 같은 이름 파일이 있으면 그것을, 없으면 내장 프리셋.</summary>
        public static RenderProfileData Load(string name)
        {
            var path = PathOf(name);
            if (RenderProfileData.TryLoadFile(path, out var d)) return d;
            if (name == RenderProfileData.Original2010Name) return RenderProfileData.CreateOriginal2010();
            return RenderProfileData.CreateStandard();
        }

        public static RenderProfileData LoadBuiltin(string name) =>
            name == RenderProfileData.Original2010Name ? RenderProfileData.CreateOriginal2010() : RenderProfileData.CreateStandard();

        public static string Save(RenderProfileData d, string name)
        {
            var copy = d.Clone();
            copy.presetName = string.IsNullOrWhiteSpace(name) ? d.presetName : name.Trim();
            var path = PathOf(copy.presetName);
            copy.SaveFile(path);
            return path;
        }

        public static string PathOf(string name) =>
            Path.Combine(LookdevPaths.PresetDir, LookdevPaths.SafeFileName(name) + ".json");

        /// <summary>확정: 리포 data/render_profile.json + StreamingAssets 복사본 (에디터). 빌드에서는 persistentDataPath 에만.</summary>
        public static string Commit(RenderProfileData d)
        {
            if (Application.isEditor)
            {
                d.SaveFile(LookdevPaths.RepoProfileJson);
                d.SaveFile(LookdevPaths.StreamingProfileJson);
                return LookdevPaths.RepoProfileJson;
            }
            var p = Path.Combine(Application.persistentDataPath, "render_profile.json");
            d.SaveFile(p);
            return p;
        }
    }
}
