using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string, object>;

namespace CodexPulse {
    internal sealed class Quota {
        public long Minutes, Reset;
        public double Remaining;
        public string Label {
            get { return Minutes == 10080 ? "Weekly" : Minutes % 60 == 0 ? (Minutes / 60) + "h" : Minutes + "m"; }
        }
        public DateTime ResetTime {
            get { return new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(Reset).ToLocalTime(); }
        }
        public bool Expired { get { return Reset > 0 && ResetTime <= DateTime.Now; } }
        public string Percent { get { return Expired ? "—" : Remaining.ToString("0.#") + "%"; } }
    }

    // Local handoff reminders, not estimates of model accuracy.
    internal enum HealthLevel { Healthy, Fair, Degraded, Restart }
    internal sealed class SessionHealth {
        const int Span=20;
        readonly int[] compacted=new int[Span];
        int slot;
        public int Recent { get; private set; }
        public long WindowAfter { get; private set; }
        public long TokensAfter { get; private set; }
        public double PercentAfter {
            get { return WindowAfter>0 ? 100.0*TokensAfter/WindowAfter : -1; }
        }
        public void StartTurn() {
            slot=(slot+1)%Span;
            Recent-=compacted[slot];
            compacted[slot]=0;
        }
        public void RecordCompaction() {
            compacted[slot]++;
            Recent++;
        }
        public void RecordUsage(long tokens,long window) {
            TokensAfter=tokens;
            WindowAfter=window;
        }
        static HealthLevel Grade(double n,int fair,int degraded,int restart) {
            return n>=restart?HealthLevel.Restart:n>=degraded?HealthLevel.Degraded:
                n>=fair?HealthLevel.Fair:HealthLevel.Healthy;
        }
        public HealthLevel Evaluate(int turns,int count,out string reason) {
            // Use the strongest signal. Count and rate overlap and must not be added together.
            var levels=new[]{Grade(PercentAfter,8,12,15),Grade(turns,100,180,251),
                Grade(count,8,15,21),turns>=Span?Grade(Recent,2,3,5):HealthLevel.Healthy};
            var highest=levels.Max();
            if (highest==HealthLevel.Healthy) {
                reason="Within thresholds";
            } else {
                var labels=new[]{"Post-compaction usage","User turns","Compactions","Frequency"};
                reason=levels.All(value=>value==highest)?"All four indicators":
                    String.Join(", ",labels.Where((label,index)=>levels[index]==highest));
            }
            return highest;
        }
        public string Frequency(int turns) {
            int n=Math.Min(turns,Span);
            return n==0?"—":Recent+" in "+(turns>=Span?"last ":"")+n+(n==1?" turn":" turns");
        }
    }

    // Rollouts are append-only. Only parse metadata and counters; never deserialize dialogue or tool responses.
    internal sealed class Session {
        static readonly Regex Kind = new Regex("\"type\"\\s*:\\s*\"([a-z_]+)\"", RegexOptions.Compiled);
        static readonly Regex FileId = new Regex(@"([0-9a-fA-F-]{36})\.jsonl$");
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength=2097152 };
        // Only recent duplicate start events need to be remembered, not the full history of a long-lived chat.
        readonly HashSet<string> turns = new HashSet<string>();
        readonly Queue<string> recent = new Queue<string>();
        bool FirstStart(string id) {
            if (id=="") return true;
            if (!turns.Add(id)) return false;
            recent.Enqueue(id);
            if (recent.Count>512) turns.Remove(recent.Dequeue());
            return true;
        }
        public string PathName, Id, Project, Model, Effort, Name;
        public DateTime Modified, LastEvent, LastLimit, LastUser, Created;
        public bool Active, Pending;
        public int Questions, Compactions;
        public readonly SessionHealth Health=new SessionHealth();
        public long Context, Window, Total, Before, After, Offset, BytesRead;
        public long Input, Output, Cached;
        public readonly List<Quota> Limits = new List<Quota>();
        public string ShortId { get { return Id.Substring(0, Math.Min(8, Id.Length)); } }
        public double Used { get { return Window == 0 ? 0 : Context * 100.0 / Window; } }
        public string Reduction {
            get {
                if (Pending) return "Pending";
                if (Before <= 0 || After <= 0) return "—";
                double diff = (1 - After / (double)Before) * 100;
                return (diff < 0 ? "↑ " : "↓ ") + Math.Abs(diff).ToString("0.#",System.Globalization.CultureInfo.InvariantCulture) + "%";
            }
        }
        public string Title { get { return String.IsNullOrWhiteSpace(Name) ? "Untitled session" : Name; } }
        public static string Str(Obj d, string key) {
            object v;
            return d != null && d.TryGetValue(key, out v) && v != null ? v.ToString() : "";
        }
        static Obj Sub(Obj d, string key) {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as Obj : null;
        }
        static long Num(Obj d,string key) {
            long n;
            return Int64.TryParse(Str(d,key),out n) ? n : 0;
        }
        static FileStream Open(string file) {
            return new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete,4096,FileOptions.SequentialScan);
        }
        public static Session Identify(string file) {
            using (var reader = new StreamReader(Open(file), Encoding.UTF8)) {
                var line = reader.ReadLine();
                if (String.IsNullOrWhiteSpace(line)) return null;
                var metadata = new JavaScriptSerializer().Deserialize<Obj>(line);
                var p = Sub(metadata,"payload");
                if (Str(metadata,"type") != "session_meta" || p == null) return null;
                if (Sub(p,"source") != null || Str(p,"source") == "subagent" || Str(p,"thread_source") == "subagent") return null;
                var id = Str(p,"id");
                if (id == "") id = FileId.Match(file).Groups[1].Value;
                var project = Path.GetFileName(Str(p,"cwd").TrimEnd('\\','/'));
                return new Session { PathName=file, Id=id, Project=String.IsNullOrWhiteSpace(project) ? "Codex" : project };
            }
        }

        void Usage(long context, Obj counters) {
            long total=Num(counters,"total_tokens");
            if (total>0) {
                Input=Num(counters,"input_tokens");
                Output=Num(counters,"output_tokens");
                Cached=Num(counters,"cached_input_tokens");
            }
            if (total > 0) Total = total;
            if (context <= 0) return;
            if (Pending && context != Before) {
                After = context;
                Health.RecordUsage(context,Window);
                Pending = false;
            }
            Context = context;
        }
        void ReadLimits(Obj limits) {
            string id = Str(limits,"limit_id");
            if (limits == null || (id != "" && id != "codex")) return;
            var found = new List<Quota>();
            foreach (string key in new[] { "primary","secondary" }) {
                var slot = Sub(limits,key);
                long minutes = Num(slot,"window_minutes");
                if (minutes <= 0 || !slot.ContainsKey("used_percent") || slot["used_percent"] == null) continue;
                long reset = Num(slot,"resets_at");
                if (reset < 0 || reset > 253402200000L) continue;
                found.Add(new Quota { Minutes=minutes, Reset=reset, Remaining=Math.Max(0,100-Convert.ToDouble(slot["used_percent"])) });
            }
            if (found.Count == 0) return;
            Limits.Clear();
            Limits.AddRange(found.OrderBy(q => q.Minutes));
            LastLimit = LastEvent;
        }
        void Parse(string line) {
            var kind = Kind.Match(line,0,Math.Min(220,line.Length));
            if (!kind.Success) return;
            string tag = kind.Groups[1].Value;
            if (tag == "compacted") {
                Compactions++;
                Health.RecordCompaction();
                Before = Context;
                After = 0;
                Pending = true;
                return;
            }
            if (tag == "event_msg") {
                string sub = kind.NextMatch().Groups[1].Value;
                if (sub != "task_started" && sub != "task_complete" && sub != "turn_aborted" && sub != "token_count") return;
            } else if (tag != "turn_context" && tag != "token_usage_record") return;
            var row = json.Deserialize<Obj>(line);
            var p = Sub(row,"payload");
            if (p == null) return;
            DateTime stamp;
            if (DateTime.TryParse(Str(row,"timestamp"),out stamp)) LastEvent=stamp.ToLocalTime();
            if (tag == "turn_context" || tag == "token_usage_record") {
                if (Str(p,"model") != "") Model=Str(p,"model");
                if (Str(p,"effort") != "") Effort=Str(p,"effort");
                if (tag == "token_usage_record") Usage(Num(Sub(p,"usage"),"total_tokens"),Sub(p,"thread_token_usage"));
                return;
            }
            switch(Str(p,"type")) {
                case "task_started":
                    string trigger = Str(Sub(p,"turn_attribution"),"turn_trigger");
                    string id = Str(p,"turn_id");
                    if ((trigger == "" || trigger == "composer" || trigger == "queue" || trigger == "user")
                        && FirstStart(id)) {
                        Questions++;
                        Health.StartTurn();
                        LastUser=LastEvent;
                    }
                    Active = true;
                    if (Num(p,"model_context_window") > 0) Window=Num(p,"model_context_window");
                    break;
                case "task_complete":
                case "turn_aborted":
                    Active=false;
                    break;
                case "token_count":
                    var info = Sub(p,"info");
                    if (Num(info,"model_context_window") > 0) Window=Num(info,"model_context_window");
                    Usage(Num(Sub(info,"last_token_usage"),"total_tokens"),Sub(info,"total_token_usage"));
                    ReadLimits(Sub(p,"rate_limits"));
                    break;
            }
        }

        // Keep at most the prefix of one large record. Commit the cursor only at LF, including after split UTF-8 writes.
        public void Refresh() {
            using (var input = Open(PathName)) {
                if (input.Length <= Offset) return;
                input.Position=Offset;
                byte[] chunk=new byte[Math.Min(65536,Math.Max(4096,input.Length-Offset))];
                using (var line=new MemoryStream()) {
                    int size;
                    long endOfSnapshot=input.Length;
                    while (input.Position<endOfSnapshot && (size=input.Read(chunk,0,(int)Math.Min(chunk.Length,endOfSnapshot-input.Position))) > 0) {
                        BytesRead+=size;
                        int begin=0;
                        while (begin < size) {
                            int end=Array.IndexOf<byte>(chunk,10,begin,size-begin);
                            int length=(end < 0 ? size : end)-begin;
                            int prefix=Math.Min(length,Math.Max(0,384-(int)line.Length));
                            if (prefix>0) line.Write(chunk,begin,prefix);
                            if (length>prefix && line.Length<1048576 && !SkipBody(line))
                                line.Write(chunk,begin+prefix,Math.Min(length-prefix,1048576-(int)line.Length));
                            if (end < 0) break;
                            try {
                                Parse(Encoding.UTF8.GetString(line.GetBuffer(),0,(int)line.Length));
                            } catch (ArgumentException) {} catch (InvalidOperationException) {} catch (FormatException) {}
                            line.SetLength(0);
                            Offset=input.Position-size+end+1;
                            begin=end+1;
                        }
                    }
                }
            }
        }
        static bool SkipBody(MemoryStream line) {
            string head=Encoding.UTF8.GetString(line.GetBuffer(),0,384);
            return head.Contains("\"response_item\"") || head.Contains("\"compacted\"") || head.Contains("\"item_completed\"")
                || head.Contains("\"world_state\"") || head.Contains("\"item_started\"");
        }
    }
}
