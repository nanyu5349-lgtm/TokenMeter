using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

public class CodexFeed {
    public class Usage {
        public long input_tokens, cached_input_tokens, output_tokens, reasoning_output_tokens;
    }
    public class Info { public Usage total_token_usage, last_token_usage; }
    public class Payload {
        public string type, model;
        public Usage usage, thread_token_usage;
        public Info info;
    }
    public class Entry { public string timestamp, type; public Payload payload; }
    class Cursor {
        public long Offset;
        public Usage Previous;
        public DateTime Activity;
        public bool Running;
        public List<byte> Partial = new List<byte>();
        public bool Skip;
    }
    readonly Dictionary<string,Cursor> files = new Dictionary<string,Cursor>();
    readonly List<Tuple<DateTime,long>> recent = new List<Tuple<DateTime,long>>();
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    readonly DateTime start = DateTime.UtcNow;
    DateTime day = DateTime.Today;
    public string Root = Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex"),"sessions");
    public Usage Today = new Usage();
    public long SinceStart;
    public string Model = "等待模型记录", Error = "";
    public DateTime Latest;
    public int Active, Quiet;
    public double Peak;
    static readonly Regex header = new Regex(@"^\{""timestamp"":""[^""]+""[^{}]*""type"":""(token_usage_record|event_msg)"",""payload"":\{",RegexOptions.Compiled);

    void Parse(Cursor file,string line) {
        var match = header.Match(line);
        if (!match.Success) return;
        if (match.Groups[1].Value=="event_msg" &&
            !Regex.IsMatch(line.Substring(match.Length),@"^""type"":""(token_count|task_started|task_complete|turn_aborted)""")) return;
        var entry = json.Deserialize<Entry>(line);
        var time = DateTimeOffset.Parse(entry.timestamp).UtcDateTime;
        var p = entry.payload;
        file.Activity = time;
        if (p.type=="task_started") { file.Running=true; return; }
        if (p.type=="task_complete" || p.type=="turn_aborted") { file.Running=false; return; }
        var totals = p.thread_token_usage ?? (p.info==null ? null : p.info.total_token_usage);
        if (totals==null) return;
        var last = p.usage ?? (p.info==null ? null : p.info.last_token_usage);
        var old = file.Previous;
        file.Previous = totals;
        // Both event formats carry the same cumulative counters for a response.
        if (old!=null && old.output_tokens==totals.output_tokens && old.input_tokens==totals.input_tokens) return;
        var delta = last ?? totals;
        if (old!=null && totals.output_tokens>=old.output_tokens && totals.input_tokens>=old.input_tokens) {
            delta = new Usage {
                output_tokens=totals.output_tokens-old.output_tokens,
                input_tokens=totals.input_tokens-old.input_tokens,
                cached_input_tokens=Math.Max(0,totals.cached_input_tokens-old.cached_input_tokens),
                reasoning_output_tokens=Math.Max(0,totals.reasoning_output_tokens-old.reasoning_output_tokens)
            };
        }
        if (time>=Latest) {
            Latest=time;
            if (!String.IsNullOrEmpty(p.model)) Model=p.model;
        }
        if (time.ToLocalTime().Date==day) {
            Today.output_tokens+=delta.output_tokens;
            Today.input_tokens+=delta.input_tokens;
            Today.cached_input_tokens+=delta.cached_input_tokens;
            Today.reasoning_output_tokens+=delta.reasoning_output_tokens;
        }
        if (time>=start) SinceStart+=delta.output_tokens;
        if (time>=DateTime.UtcNow.AddMinutes(-3)) recent.Add(Tuple.Create(time,delta.output_tokens));
    }

    readonly byte[] buffer = new byte[65536];
    void Read(string path) {
        Cursor file;
        if (!files.TryGetValue(path,out file)) files[path]=file=new Cursor();
        using (var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
            if (stream.Length<file.Offset) { file.Offset=0; file.Partial.Clear(); file.Skip=false; }
            stream.Position=file.Offset;
            int count;
            while ((count=stream.Read(buffer,0,buffer.Length))>0) {
                for (int i=0;i<count;i++) {
                    if (buffer[i]==10) {
                        if (!file.Skip) {
                            try { Parse(file,Encoding.UTF8.GetString(file.Partial.ToArray())); }
                            catch (Exception) { Error="部分记录解析失败"; }
                        }
                        file.Partial.Clear();
                        file.Skip=false;
                    } else if (!file.Skip) {
                        if (file.Partial.Count<65536) file.Partial.Add(buffer[i]);
                        else file.Skip=true;
                    }
                }
                file.Offset+=count;
            }
        }
    }
    public double Rate(DateTime time) {
        var from=time.AddSeconds(-30);
        return recent.Where(x=>x.Item1>from && x.Item1<=time).Sum(x=>x.Item2)/30.0;
    }
    public void Poll() {
        if (day!=DateTime.Today) { day=DateTime.Today; Today=new Usage(); }
        Error="";
        try {
            foreach (var path in Directory.EnumerateFiles(Root,"rollout-*.jsonl",SearchOption.AllDirectories)) {
                if (File.GetLastWriteTime(path)<day.AddMinutes(-3)) continue;
                try { Read(path); } catch (IOException) { Error="部分会话读取失败"; }
            }
        } catch (Exception) { Error="无法读取会话目录"; }
        var now=DateTime.UtcNow;
        recent.RemoveAll(x=>x.Item1<now.AddSeconds(-155));
        Peak=Math.Max(Peak,Rate(now));
        Active=files.Values.Count(f=>f.Running && f.Activity>now.AddSeconds(-60));
        Quiet=files.Values.Count(f=>f.Running && f.Activity<=now.AddSeconds(-60) && f.Activity>now.AddHours(-1));
    }
}
