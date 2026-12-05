// TjaParser.cs
// TJA(太鼓さん次郎形式)パーサー for Unity (C# 7.3+ / .NET Standard 2.0+)
//
// 使い方:
//   var song = TjaParser.Parse(File.ReadAllBytes(path));
//   var course = song.Courses[CourseType.Oni];
//   foreach (var n in course.GetNotes(BranchType.Normal)) { ... n.Time ... }
//
// 出力される時刻はすべて「音源の再生位置(秒)」基準です。
// OFFSET は適用済みなので、AudioSource の再生時刻とそのまま比較できます。
//
// 非対応(スキップ): STYLE:Double の譜面(2P)、複素数SCROLL、#SECTION など

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TjaPlayer
{
    public enum NoteType
    {
        Don = 1,      // ドン
        Ka = 2,       // カッ
        DonBig = 3,   // 大ドン
        KaBig = 4,    // 大カッ
        Roll = 5,     // 連打
        RollBig = 6,  // 大連打
        Balloon = 7,  // 風船
        RollEnd = 8,  // 連打終了(ノーツとしては出力されません)
        Kusudama = 9  // くすだま
    }

    public enum CourseType { Easy = 0, Normal = 1, Hard = 2, Oni = 3, Edit = 4 }

    public enum BranchType { Common = 0, Normal = 1, Expert = 2, Master = 3 }

    public class TjaNote
    {
        public NoteType Type;
        public double Time;        // 秒(音源基準)
        public double EndTime;     // 連打・風船の終了時刻(それ以外は Time と同じ)
        public double Bpm;         // このノーツ時点のBPM
        public double Scroll;      // このノーツ時点の #SCROLL
        public bool Gogo;          // ゴーゴータイム中か
        public int BalloonCount;   // 風船・くすだまの必要打数
        public BranchType Branch;  // 所属する分岐(分岐なしは Common)

        public bool IsRoll
        {
            get { return Type == NoteType.Roll || Type == NoteType.RollBig; }
        }
        public bool IsBalloon
        {
            get { return Type == NoteType.Balloon || Type == NoteType.Kusudama; }
        }
        public bool IsHitNote
        {
            get { return Type >= NoteType.Don && Type <= NoteType.KaBig; }
        }
        public bool IsBig
        {
            get { return Type == NoteType.DonBig || Type == NoteType.KaBig || Type == NoteType.RollBig; }
        }
    }

    public class TjaBarLine
    {
        public double Time;
        public double Bpm;
        public double Scroll;
        public BranchType Branch;
    }

    /// <summary>#BRANCHSTART の情報(分岐条件)</summary>
    public class TjaBranchPoint
    {
        public double Time;
        public char Kind;       // 'p' = 精度, 'r' = 連打数, 's' = スコア
        public double Param1;   // 普通譜面へ/玄人譜面への閾値
        public double Param2;   // 玄人譜面/達人譜面への閾値
    }

    /// <summary>ゴーゴータイムの区間(音源基準の秒)</summary>
    public class TjaGogoRange
    {
        public double Start;
        public double End;
        public BranchType Branch;
    }

    public class TjaCourse
    {
        public CourseType Course = CourseType.Oni;
        public int Level;
        public int ScoreInit;
        public int ScoreInitStatic;   // SCOREINIT の2つ目の値(真打・固定点モード用)。無ければ0
        public int ScoreDiff;
        public List<int> Balloon = new List<int>();
        public bool IsDouble;   // STYLE:Double(現状は読み飛ばし)

        public List<TjaNote> Notes = new List<TjaNote>();
        public List<TjaBarLine> BarLines = new List<TjaBarLine>();
        public List<TjaBranchPoint> BranchPoints = new List<TjaBranchPoint>();
        public List<TjaGogoRange> GogoRanges = new List<TjaGogoRange>();

        public bool HasBranch
        {
            get { return Notes.Any(n => n.Branch != BranchType.Common); }
        }

        /// <summary>指定分岐のノーツ(Common + 指定分岐)を時刻順で返す</summary>
        public List<TjaNote> GetNotes(BranchType branch)
        {
            return Notes
                .Where(n => n.Branch == BranchType.Common || n.Branch == branch)
                .OrderBy(n => n.Time)
                .ToList();
        }

        public List<TjaBarLine> GetBarLines(BranchType branch)
        {
            return BarLines
                .Where(b => b.Branch == BranchType.Common || b.Branch == branch)
                .OrderBy(b => b.Time)
                .ToList();
        }

        public List<TjaGogoRange> GetGogoRanges(BranchType branch)
        {
            return GogoRanges
                .Where(g => g.Branch == BranchType.Common || g.Branch == branch)
                .OrderBy(g => g.Start)
                .ToList();
        }

        /// <summary>コンボ対象(ドン/カッ)の数</summary>
        public int CountHitNotes(BranchType branch)
        {
            return GetNotes(branch).Count(n => n.IsHitNote);
        }
    }

    public class TjaSong
    {
        public string Title = "";
        public string Subtitle = "";
        public string Wave = "";
        public string Genre = "";
        public double Bpm = 120;
        public double Offset;       // TJAのOFFSET値そのまま(秒)
        public double DemoStart;
        public int SongVol = 100;
        public int SeVol = 100;
        public Dictionary<CourseType, TjaCourse> Courses = new Dictionary<CourseType, TjaCourse>();
    }

    public static class TjaParser
    {
        // ------------------------------------------------------------
        // エントリポイント
        // ------------------------------------------------------------

        public static TjaSong Parse(byte[] data)
        {
            return ParseText(Decode(data));
        }

        public static TjaSong ParseText(string text)
        {
            text = text.TrimStart('\uFEFF');

            var ctx = new Context();
            foreach (var raw in text.Split('\n'))
            {
                string line = StripComment(raw).Trim();
                if (line.Length == 0) continue;

                if (ctx.InChart) ParseChartLine(ctx, line);
                else ParseHeaderLine(ctx, line);
            }
            return ctx.Song;
        }

        // ------------------------------------------------------------
        // 文字コード
        // ------------------------------------------------------------

        public static string Decode(byte[] bytes)
        {
            // UTF-8 BOM
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

            // BOMなしUTF-8(不正バイトがあれば例外)
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException) { }

            // それ以外は Shift-JIS(CP932)とみなす
            return GetShiftJis().GetString(bytes);
        }

        static Encoding GetShiftJis()
        {
            // Unity(Mono / IL2CPP)では I18N.CJK 経由で CP932 が取得できる
            try { return Encoding.GetEncoding(932); }
            catch (Exception) { return Encoding.GetEncoding("shift_jis"); }
        }

        // ------------------------------------------------------------
        // 内部状態
        // ------------------------------------------------------------

        class ParseState
        {
            public double Time;
            public double Bpm = 120;
            public double Scroll = 1;
            public int MeasureNum = 4;
            public int MeasureDen = 4;
            public bool Gogo;
            public double GogoStart;     // 現在のゴーゴー区間の開始時刻
            public bool BarLine = true;
            public int BalloonIndex;

            public ParseState Clone() { return (ParseState)MemberwiseClone(); }
        }

        struct Entry
        {
            public bool IsNote;
            public char Char;
            public string Name;
            public string Arg;
        }

        class Context
        {
            public TjaSong Song = new TjaSong();
            public TjaCourse Course = new TjaCourse();
            public bool InChart;
            public bool Skip;

            public ParseState State = new ParseState();
            public ParseState BranchStartState;
            public BranchType Branch = BranchType.Common;

            public List<Entry> Entries = new List<Entry>();
            public TjaNote OpenRoll;
        }

        // ------------------------------------------------------------
        // ヘッダ
        // ------------------------------------------------------------

        static void ParseHeaderLine(Context ctx, string line)
        {
            if (line[0] == '#')
            {
                string name, arg;
                SplitCommand(line, out name, out arg);
                if (name == "START") BeginChart(ctx);
                return;
            }

            int idx = line.IndexOf(':');
            if (idx <= 0) return;

            string key = line.Substring(0, idx).Trim().ToUpperInvariant();
            string val = line.Substring(idx + 1).Trim();
            var song = ctx.Song;
            var course = ctx.Course;

            switch (key)
            {
                case "TITLE": song.Title = val; break;
                case "SUBTITLE": song.Subtitle = val.TrimStart('-', '+'); break;
                case "WAVE": song.Wave = val; break;
                case "GENRE": song.Genre = val; break;
                case "BPM": song.Bpm = ParseDouble(val, song.Bpm); break;
                case "OFFSET": song.Offset = ParseDouble(val, 0); break;
                case "DEMOSTART": song.DemoStart = ParseDouble(val, 0); break;
                case "SONGVOL": song.SongVol = (int)ParseDouble(val, 100); break;
                case "SEVOL": song.SeVol = (int)ParseDouble(val, 100); break;

                // --- 譜面ごとのヘッダ ---
                case "COURSE": course.Course = ParseCourse(val); break;
                case "LEVEL": course.Level = (int)ParseDouble(val, 0); break;
                case "BALLOON": course.Balloon = ParseIntList(val); break;
                case "SCOREINIT":
                    {
                        // 「SCOREINIT:1000,2810」のようにカンマ区切りで2つ書かれることがある
                        var inits = ParseIntList(val);
                        course.ScoreInit = inits.Count > 0 ? inits[0] : 0;
                        course.ScoreInitStatic = inits.Count > 1 ? inits[1] : 0;
                        break;
                    }
                case "SCOREDIFF": course.ScoreDiff = ParseIntList(val).FirstOrDefault(); break;
                case "STYLE":
                    string v = val.ToLowerInvariant();
                    course.IsDouble = v == "double" || v == "2p" || v == "2";
                    break;
            }
        }

        static CourseType ParseCourse(string val)
        {
            switch (val.Trim().ToLowerInvariant())
            {
                case "easy": case "0": return CourseType.Easy;
                case "normal": case "1": return CourseType.Normal;
                case "hard": case "2": return CourseType.Hard;
                case "oni": case "3": return CourseType.Oni;
                case "edit": case "ura": case "4": return CourseType.Edit;
                default: return CourseType.Oni;
            }
        }

        // ------------------------------------------------------------
        // 譜面
        // ------------------------------------------------------------

        static void BeginChart(Context ctx)
        {
            ctx.InChart = true;
            ctx.Skip = ctx.Course.IsDouble;

            ctx.State = new ParseState
            {
                Time = -ctx.Song.Offset,   // OFFSET:-1.5 → 譜面の頭は音源の1.5秒地点
                Bpm = ctx.Song.Bpm > 0 ? ctx.Song.Bpm : 120
            };
            ctx.BranchStartState = null;
            ctx.Branch = BranchType.Common;
            ctx.Entries.Clear();
            ctx.OpenRoll = null;
        }

        static void EndChart(Context ctx)
        {
            if (ctx.Entries.Count > 0) FlushMeasure(ctx);   // 最後の「,」忘れ対策

            // #GOGOEND が無いまま終わった場合は、譜面の終わりで閉じる
            if (ctx.State.Gogo)
            {
                AddGogoRange(ctx, ctx.State.GogoStart, ctx.State.Time);
                ctx.State.Gogo = false;
            }

            if (!ctx.Skip)
                ctx.Song.Courses[ctx.Course.Course] = ctx.Course;

            ctx.InChart = false;
            ctx.Course = new TjaCourse();   // 次のCOURSEセクション用
        }

        static void ParseChartLine(Context ctx, string line)
        {
            if (line[0] == '#')
            {
                HandleCommand(ctx, line);
                return;
            }

            foreach (char c in line)
            {
                if (c == ',') FlushMeasure(ctx);
                else if (c >= '0' && c <= '9')
                    ctx.Entries.Add(new Entry { IsNote = true, Char = c });
            }
        }

        static void HandleCommand(Context ctx, string line)
        {
            string name, arg;
            SplitCommand(line, out name, out arg);
            var s = ctx.State;

            switch (name)
            {
                case "END":
                    EndChart(ctx);
                    break;

                // 小節内の位置に依存する命令 → 順序を保ったまま小節確定時に適用
                case "BPMCHANGE":
                case "SCROLL":
                case "DELAY":
                case "GOGOSTART":
                case "GOGOEND":
                    ctx.Entries.Add(new Entry { Name = name, Arg = arg });
                    break;

                // 小節単位の命令 → 即時適用
                case "MEASURE":
                    {
                        var p = arg.Split('/');
                        int a, b;
                        if (p.Length == 2 &&
                            int.TryParse(p[0].Trim(), out a) &&
                            int.TryParse(p[1].Trim(), out b) && a > 0 && b > 0)
                        {
                            s.MeasureNum = a;
                            s.MeasureDen = b;
                        }
                        break;
                    }
                case "BARLINEON": s.BarLine = true; break;
                case "BARLINEOFF": s.BarLine = false; break;

                // 譜面分岐
                case "BRANCHSTART":
                    {
                        ctx.BranchStartState = s.Clone();
                        var p = arg.Split(',');
                        var bp = new TjaBranchPoint { Time = s.Time };
                        bp.Kind = p.Length > 0 && p[0].Trim().Length > 0 ? char.ToLowerInvariant(p[0].Trim()[0]) : 'p';
                        bp.Param1 = p.Length > 1 ? ParseDouble(p[1], 0) : 0;
                        bp.Param2 = p.Length > 2 ? ParseDouble(p[2], 0) : 0;
                        if (!ctx.Skip) ctx.Course.BranchPoints.Add(bp);
                        break;
                    }
                case "N": EnterBranch(ctx, BranchType.Normal); break;
                case "E": EnterBranch(ctx, BranchType.Expert); break;
                case "M": EnterBranch(ctx, BranchType.Master); break;
                case "BRANCHEND":
                    ctx.Branch = BranchType.Common;
                    break;
            }
        }

        static void EnterBranch(Context ctx, BranchType branch)
        {
            if (ctx.Entries.Count > 0) FlushMeasure(ctx);
            if (ctx.BranchStartState != null)
                ctx.State = ctx.BranchStartState.Clone();   // 各分岐は同じ時刻・状態から開始
            ctx.Branch = branch;
            ctx.OpenRoll = null;
        }

        // ------------------------------------------------------------
        // 小節の確定(ここで絶対時刻を計算する)
        // ------------------------------------------------------------

        static void FlushMeasure(Context ctx)
        {
            var s = ctx.State;
            var course = ctx.Course;

            // 小節線
            if (!ctx.Skip && s.BarLine)
            {
                course.BarLines.Add(new TjaBarLine
                {
                    Time = s.Time,
                    Bpm = s.Bpm,
                    Scroll = s.Scroll,
                    Branch = ctx.Branch
                });
            }

            int n = 0;
            foreach (var e in ctx.Entries) if (e.IsNote) n++;

            // 1小節の拍数(4/4 → 4拍)
            double beats = 4.0 * s.MeasureNum / s.MeasureDen;

            foreach (var e in ctx.Entries)
            {
                if (!e.IsNote)
                {
                    ApplyCommand(ctx, e);
                    continue;
                }

                if (e.Char != '0') EmitNote(ctx, e.Char);

                // 1文字ぶんの長さ = 1拍(60/BPM) × 拍数 / 文字数
                s.Time += 60.0 / s.Bpm * beats / n;
            }

            // 文字が1つもない小節(「,」だけ)は1小節ぶん進める
            if (n == 0) s.Time += 60.0 / s.Bpm * beats;

            ctx.Entries.Clear();
        }

        static void ApplyCommand(Context ctx, Entry e)
        {
            var s = ctx.State;
            switch (e.Name)
            {
                case "BPMCHANGE":
                    {
                        double v = ParseDouble(e.Arg, 0);
                        if (v > 0) s.Bpm = v;
                        break;
                    }
                case "SCROLL":
                    s.Scroll = ParseDouble(e.Arg, s.Scroll);
                    break;
                case "DELAY":
                    s.Time += ParseDouble(e.Arg, 0);
                    break;
                case "GOGOSTART":
                    if (!s.Gogo)
                    {
                        s.Gogo = true;
                        s.GogoStart = s.Time;
                    }
                    break;
                case "GOGOEND":
                    if (s.Gogo)
                    {
                        s.Gogo = false;
                        AddGogoRange(ctx, s.GogoStart, s.Time);
                    }
                    break;
            }
        }

        static void AddGogoRange(Context ctx, double start, double end)
        {
            if (ctx.Skip || end <= start) return;
            ctx.Course.GogoRanges.Add(new TjaGogoRange
            {
                Start = start,
                End = end,
                Branch = ctx.Branch
            });
        }

        static void EmitNote(Context ctx, char c)
        {
            var s = ctx.State;
            int v = c - '0';

            // 連打終了
            if (v == 8)
            {
                if (ctx.OpenRoll != null)
                {
                    ctx.OpenRoll.EndTime = s.Time;
                    ctx.OpenRoll = null;
                }
                return;
            }
            if (v < 1 || v > 9) return;

            var note = new TjaNote
            {
                Type = (NoteType)v,
                Time = s.Time,
                EndTime = s.Time,
                Bpm = s.Bpm,
                Scroll = s.Scroll,
                Gogo = s.Gogo,
                Branch = ctx.Branch
            };

            if (note.IsBalloon)
            {
                var list = ctx.Course.Balloon;
                note.BalloonCount = s.BalloonIndex < list.Count ? list[s.BalloonIndex] : 5;
                s.BalloonIndex++;
            }

            if (note.IsRoll || note.IsBalloon)
                ctx.OpenRoll = note;

            if (!ctx.Skip) ctx.Course.Notes.Add(note);
        }

        // ------------------------------------------------------------
        // ユーティリティ
        // ------------------------------------------------------------

        static string StripComment(string line)
        {
            int i = line.IndexOf("//", StringComparison.Ordinal);
            return i >= 0 ? line.Substring(0, i) : line;
        }

        /// <summary>"#BPMCHANGE 120" → name="BPMCHANGE", arg="120"</summary>
        static void SplitCommand(string line, out string name, out string arg)
        {
            string body = line.Substring(1).Trim();
            int sp = body.IndexOfAny(new[] { ' ', '\t' });
            if (sp < 0)
            {
                name = body.ToUpperInvariant();
                arg = "";
            }
            else
            {
                name = body.Substring(0, sp).ToUpperInvariant();
                arg = body.Substring(sp + 1).Trim();
            }
        }

        static double ParseDouble(string s, double fallback)
        {
            double v;
            return double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)
                ? v : fallback;
        }

        static List<int> ParseIntList(string s)
        {
            var list = new List<int>();
            foreach (var part in s.Split(','))
            {
                int v;
                if (int.TryParse(part.Trim(), out v)) list.Add(v);
            }
            return list;
        }
    }
}
