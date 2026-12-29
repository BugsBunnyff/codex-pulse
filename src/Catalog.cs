using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using Obj = System.Collections.Generic.Dictionary<string,object>;

namespace CodexPulse {
    internal sealed class Catalog {
        readonly string home;
        readonly Dictionary<string,Session> files=new Dictionary<string,Session>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> titles=new Dictionary<string,string>();
        readonly Dictionary<string,DateTime> skipped=new Dictionary<string,DateTime>();
        DateTime indexStamp;
        readonly ConcurrentDictionary<string,byte> changed=new ConcurrentDictionary<string,byte>(StringComparer.OrdinalIgnoreCase);
        public void Notify(string file) { changed[file]=1; }
        public void Update() {
            if (changed.IsEmpty) return;
            bool sort=false;
            foreach (string file in changed.Keys) {
                byte removed;
                if (!changed.TryRemove(file,out removed)) continue;
                if (skipped.ContainsKey(file)) continue;
                Session s;
                if (!files.TryGetValue(file,out s)) { Scan(); return; }
                var info=new FileInfo(file);
                if (!info.Exists || info.Length<s.Offset || info.CreationTimeUtc!=s.Created) { Scan(); return; }
                if (info.Length==s.Offset) continue;
                try {
                    DateTime before=s.LastUser;
                    s.Refresh();
                    s.Modified=info.LastWriteTime;
                    if (before!=s.LastUser) sort=true;
                } catch (IOException) { Notify(file); }
            }
            if (sort) All=All.OrderByDescending(s=>s.LastUser==DateTime.MinValue?s.Modified:s.LastUser).ToArray();
        }
        public Catalog(string root) { home=root; }
        public Session[] All = new Session[0];
        public string FocusId="";
        public void SetFocus(string title) {
            FocusId="";
            if (String.IsNullOrWhiteSpace(title)) return;
            foreach(var s in All) {
                if (!String.Equals((s.Name??"").Trim(),title,StringComparison.Ordinal)) continue;
                if (FocusId!="") { FocusId=""; return; }
                FocusId=s.Id;
            }
        }
        public Session Select(string pinned) {
            string id=String.IsNullOrEmpty(pinned)?FocusId:pinned;
            return All.FirstOrDefault(s => s.Id==id) ?? All.FirstOrDefault();
        }
        public Session Account { get { return All.Where(s=>s.LastLimit!=DateTime.MinValue).OrderByDescending(s=>s.LastLimit).FirstOrDefault(); } }
        void Index() {
            string path=Path.Combine(home,"session_index.jsonl");
            if (!File.Exists(path) || File.GetLastWriteTimeUtc(path)==indexStamp) return;
            var json=new JavaScriptSerializer();
            titles.Clear();
            using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite | FileShare.Delete))
            using (var reader=new StreamReader(file)) {
                string line;
                while ((line=reader.ReadLine())!=null) {
                    try {
                        var row=json.Deserialize<Obj>(line);
                        var name=Session.Str(row,"thread_name");
                        if (name!="") titles[Session.Str(row,"id")]=name.Replace('\n',' ').Replace('\r',' ');
                    } catch (ArgumentException) {} catch (InvalidOperationException) {}
                }
            }
            indexStamp=File.GetLastWriteTimeUtc(path);
        }
        public void Scan() {
            string path=Path.Combine(home,"sessions");
            if (!Directory.Exists(path)) return;
            changed.Clear();
            try { Index(); } catch (IOException) {}
            var list=new List<Session>();
            var seenSkipped=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("rollout-*.jsonl",SearchOption.AllDirectories)) {
                try {
                    DateTime ignoreTime;
                    if (skipped.TryGetValue(file.FullName,out ignoreTime) && ignoreTime==file.CreationTimeUtc) {
                        seenSkipped.Add(file.FullName);
                        continue;
                    }
                    Session s;
                    if (!files.TryGetValue(file.FullName,out s) || file.Length<s.Offset || s.Created!=file.CreationTimeUtc) {
                        if (file.Length==0) continue;
                        s=Session.Identify(file.FullName);
                        if (s==null) {
                            skipped[file.FullName]=file.CreationTimeUtc;
                            seenSkipped.Add(file.FullName);
                            continue;
                        }
                        files[file.FullName]=s;
                        s.Created=file.CreationTimeUtc;
                    }
                    if (file.Length>s.Offset) s.Refresh();
                    s.Modified=file.LastWriteTime;
                    titles.TryGetValue(s.Id,out s.Name);
                    list.Add(s);
                } catch (IOException) {} catch (UnauthorizedAccessException) {}
                  catch (ArgumentException) {} catch (InvalidOperationException) {}
            }
            All=list.OrderByDescending(s=>s.LastUser==DateTime.MinValue ? s.Modified : s.LastUser)
                .ThenByDescending(s=>s.Modified).ToArray();
            var live=new HashSet<string>(list.Select(s=>s.PathName),StringComparer.OrdinalIgnoreCase);
            foreach (var missing in files.Keys.Where(k=>!live.Contains(k)).ToArray()) files.Remove(missing);
            foreach (var missing in skipped.Keys.Where(k=>!seenSkipped.Contains(k)).ToArray()) skipped.Remove(missing);
        }
    }
}
