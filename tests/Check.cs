using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace CodexPulse {
    internal static class Check {
        public static void Stress(string folder) {
            string test=Path.Combine(folder,"check-"+Guid.NewGuid().ToString("N")+".jsonl");
            var s=new Session { PathName=test };
            string row="{\"type\":\"token_usage_record\",\"payload\":{\"usage\":{\"total_tokens\":321}}}\n";
            string block=String.Concat(Enumerable.Repeat(row,100));
            using (var output=new FileStream(test,FileMode.CreateNew,FileAccess.Write,FileShare.ReadWrite)) {
                var bytes=Encoding.UTF8.GetBytes(block);
                for (int round=0;round<1000;round++) {
                    output.Write(bytes,0,bytes.Length);
                    output.Flush();
                    s.Refresh();
                    Assert(s.Offset==output.Length && s.BytesRead==output.Length && s.Context==321,"incremental stress");
                }
            }
            File.Delete(test);
        }
        static void Assert(bool ok, string test) {
            if (!ok) throw new Exception("Failed: " + test);
        }
        static void CheckHealth() {
            var h=new SessionHealth();
            string why;
            Assert(h.Evaluate(0,0,out why)==HealthLevel.Healthy && h.PercentAfter<0,"new session");
            Assert(h.Evaluate(250,20,out why)==HealthLevel.Degraded,"below restart thresholds");
            Assert(h.Evaluate(251,0,out why)==HealthLevel.Restart && why=="User turns","turn threshold");
            Assert(h.Evaluate(10,21,out why)==HealthLevel.Restart && why=="Compactions","count threshold");
            h.RecordUsage(80,1000);
            Assert(h.Evaluate(1,1,out why)==HealthLevel.Fair,"usage fair");
            h.RecordUsage(149,1000);
            Assert(h.Evaluate(1,1,out why)==HealthLevel.Degraded,"usage degraded");
            h.RecordUsage(150,1000);
            Assert(h.Evaluate(1,1,out why)==HealthLevel.Restart,"15% inclusive");
            h=new SessionHealth();
            for(int i=0;i<20;i++) h.StartTurn();
            for(int i=0;i<5;i++) h.RecordCompaction();
            Assert(h.Evaluate(19,5,out why)==HealthLevel.Healthy,"short sample");
            Assert(h.Evaluate(20,5,out why)==HealthLevel.Restart && why=="Frequency","recent spike");
            for(int i=0;i<19;i++) h.StartTurn();
            Assert(h.Recent==5,"window includes first turn");
            h.StartTurn();
            Assert(h.Recent==0 && h.Evaluate(40,5,out why)==HealthLevel.Healthy,"rolling eviction");
        }
        public static void Run(string folder) {
            CheckHealth();
            var home=Path.Combine(folder, "check-" + Guid.NewGuid().ToString("N"));
            var dir=Directory.CreateDirectory(Path.Combine(home,"sessions")).FullName;
            var a=Path.Combine(dir,"rollout-a.jsonl");
            var b=Path.Combine(dir,"rollout-b.jsonl");
            var child=Path.Combine(dir,"rollout-child.jsonl");
            var json=new JavaScriptSerializer();
            int sec=0;
            Func<string,object,string> line=(type,payload)=>json.Serialize(new{
                timestamp=new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc).AddSeconds(sec++).ToString("o"),type,payload
            }) + "\n";
            var start=new {type="task_started",turn_id="x",turn_attribution=new {turn_trigger="composer"}};
            var auto=new {type="task_started",turn_id="y",turn_attribution=new {turn_trigger="goal"}};
            var usage=new {type="token_count",info=new {model_context_window=1000,last_token_usage=new {total_tokens=800}},
                rate_limits=new { limit_id="codex",primary=new {window_minutes=300,used_percent=20},secondary=new {window_minutes=10080,used_percent=90} }};
            var data=line("session_meta",new {id="a",source="vscode"}) + line("event_msg",start) + line("event_msg",start)
                + line("event_msg",usage)+line("compacted",new {}) ;
            var part=line("token_usage_record",new {usage=new {total_tokens=200},thread_token_usage=new {total_tokens=2311}});
            File.WriteAllText(a,data+part.Substring(0,30));
            var catalog=new Catalog(home);
            catalog.Scan();
            var s=catalog.Select("");
            Assert(s.Questions==1 && s.Active && s.Pending && s.Compactions==1 && s.Before==800,"turn deduplication and partial write");
            Assert(s.Limits.Count==2 && s.Limits[0].Remaining==80 && s.Limits[1].Remaining==10,"5h + weekly limits");
            File.AppendAllText(a,part.Substring(30)+line("event_msg",new {type="task_complete"}));
            catalog.Notify(a);
            catalog.Update();
            Assert(s.After==200 && s.Total==2311 && s.Used==20 && !s.Active && !s.Pending,"incremental usage + compaction");
            Assert(s.Health.PercentAfter==20 && s.Health.Recent==1,"first usage after compaction");
            File.AppendAllText(a,line("event_msg",new {type="token_count",info=new {model_context_window=2000,last_token_usage=new {total_tokens=350}}}));
            catalog.Notify(a);
            catalog.Update();
            Assert(s.Health.PercentAfter==20 && s.Used==17.5,"historical window stays fixed");
            var bytes=s.BytesRead;
            catalog.Scan();
            Assert(s.BytesRead==bytes,"no reread");
            File.WriteAllText(b,line("session_meta",new {id="b",source="cli"})+line("event_msg",start));
            File.WriteAllText(child,line("session_meta",new {id="child",source=new {subagent="spawn"}})+line("event_msg",start));
            File.AppendAllText(a,line("event_msg",auto));
            catalog.Scan();
            Assert(catalog.All.Length==2 && catalog.Select("").Id=="b" && catalog.Select("a").Questions==1,"follow + pin + exclude subagents and goal");
            catalog.Select("a").Name="First";
            catalog.Select("b").Name="Second";
            catalog.SetFocus("First");
            Assert(catalog.Select("").Id=="a" && catalog.Select("b").Id=="b","focus and explicit lock");
            catalog.Select("b").Name="First";
            catalog.SetFocus("First");
            Assert(catalog.FocusId=="" && catalog.Select("").Id=="b","ambiguous titles fall back");
            catalog.SetFocus("");
            File.AppendAllText(a,line("event_msg",new {type="task_started",turn_id="z",turn_attribution=new {turn_trigger="queue"}}));
            catalog.Notify(a);
            catalog.Update();
            Assert(catalog.Select("").Id=="a" && catalog.Select("").Questions==2,"follow queued question");
            File.WriteAllText(a,line("session_meta",new {id="a",source="vscode"}));
            catalog.Scan();
            Assert(catalog.Select("a").Questions==0,"truncation");
            File.Delete(a);
            File.Delete(b);
            File.Delete(child);
            Directory.Delete(dir);
            Directory.Delete(home);
        }
    }
}
