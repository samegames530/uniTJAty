// SongLibrary.cs
// 曲フォルダを走査して TJA を読み込む。曲選択 → プレイ画面への受け渡しもここ。

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace TjaPlayer
{
    /// <summary>曲選択で決めた内容。プレイシーンの ChartPlayer が読む</summary>
    public static class ChartSelection
    {
        public static string TjaPath;                      // 絶対パス
        public static CourseType Course = CourseType.Oni;

        public static bool HasSelection
        {
            get { return !string.IsNullOrEmpty(TjaPath); }
        }
    }

    /// <summary>曲1つぶん(TJAファイル1つ)</summary>
    public class SongEntry
    {
        public string TjaPath;
        public string Folder;
        public TjaSong Song;

        public string WavePath
        {
            get
            {
                return string.IsNullOrEmpty(Song.Wave) ? null : Path.Combine(Folder, Song.Wave);
            }
        }

        public bool Has(CourseType type)
        {
            return Song.Courses.ContainsKey(type);
        }

        public TjaCourse Get(CourseType type)
        {
            TjaCourse c;
            return Song.Courses.TryGetValue(type, out c) ? c : null;
        }
    }

    public static class SongLibrary
    {
        /// <summary>絶対パスならそのまま、相対パスなら StreamingAssets 以下として扱う</summary>
        public static string ResolveRoot(string folder)
        {
            return Path.IsPathRooted(folder)
                ? folder
                : Path.Combine(Application.streamingAssetsPath, folder);
        }

        /// <summary>
        /// root 以下の .tja をすべて読み込む(サブフォルダも対象)。
        /// 多いと重いので、数ファイルごとに1フレーム空ける。
        /// </summary>
        public static IEnumerator Scan(string root, List<SongEntry> result, int filesPerFrame = 8)
        {
            result.Clear();

            if (!Directory.Exists(root))
            {
                Debug.LogWarning("曲フォルダが見つかりません: " + root);
                yield break;
            }

            int count = 0;
            foreach (string file in Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            {
                if (!string.Equals(Path.GetExtension(file), ".tja", StringComparison.OrdinalIgnoreCase))
                    continue;

                SongEntry entry = TryLoad(file);
                if (entry != null) result.Add(entry);

                if (++count % filesPerFrame == 0) yield return null;
            }

            result.Sort(Compare);
        }

        static SongEntry TryLoad(string path)
        {
            try
            {
                TjaSong song = TjaParser.Parse(File.ReadAllBytes(path));

                // 読める譜面が1つも無い TJA は曲として扱わない
                if (song.Courses.Count == 0) return null;

                if (string.IsNullOrEmpty(song.Title))
                    song.Title = Path.GetFileNameWithoutExtension(path);

                return new SongEntry
                {
                    TjaPath = path,
                    Folder = Path.GetDirectoryName(path),
                    Song = song
                };
            }
            catch (Exception ex)
            {
                Debug.LogWarning("TJAの読み込みに失敗: " + path + "\n" + ex.Message);
                return null;
            }
        }

        /// <summary>ジャンル → 曲名の順に並べる</summary>
        static int Compare(SongEntry a, SongEntry b)
        {
            int c = string.Compare(a.Song.Genre, b.Song.Genre, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;

            c = string.Compare(a.Song.Title, b.Song.Title, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;

            return string.Compare(a.TjaPath, b.TjaPath, StringComparison.OrdinalIgnoreCase);
        }

        public static AudioType GetAudioType(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".ogg": return AudioType.OGGVORBIS;
                case ".wav": return AudioType.WAV;
                case ".mp3": return AudioType.MPEG;
                default: return AudioType.UNKNOWN;
            }
        }
    }
}
