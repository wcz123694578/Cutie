using Cutie;
using Cutie.Contracts;
using Cutie.Models;
using Cutie.Tools;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

internal static class Program
{
    private static int _passed;
    private static readonly IReadOnlyDictionary<string, ToolRegistration> Tools = typeof(FakeTools).GetMethods()
        .Where(m => m.GetCustomAttributes(typeof(ToolExecutionAttribute), false).Any())
        .ToDictionary(m => m.Name, m => new ToolRegistration(m.Name, m.Name, new { }, typeof(FakeTools), m));

    private static int Main(string[] hostPaths)
    {
        try
        {
            NativeCompatibilityTests.Run(hostPaths);
            Test("reject invalid track levels before starting a VEGAS edit", () => {
                var tools = new TimelineTools();
                foreach (var db in new[] { double.NaN, double.NegativeInfinity, -97d, 1d })
                    Throws<ArgumentOutOfRangeException>(() => tools.UpdateTrack(0, volumeDb: db));
            });
            Test("preview requests reject invalid ranges before accessing VEGAS", () => {
                var tools = new PerceptionTools();
                Throws<ArgumentOutOfRangeException>(() => tools.GetMediaSegment(1, "audio", 0, 10001));
                Throws<ArgumentException>(() => tools.GetMediaSegment(1, "unknown"));
                foreach (var count in new[] { 0, 25 })
                    Throws<ArgumentOutOfRangeException>(() => tools.GetMediaSegment(1, "av", frameCount: count));
                foreach (var width in new[] { 159, 1281 })
                    Throws<ArgumentOutOfRangeException>(() => tools.GetMediaSegment(1, "av", maxWidth: width));
                Throws<ArgumentOutOfRangeException>(() => tools.GetPreviewFrame(-1));
            });
            Test("preview MCP content preserves timing and binary payload with a 2 MiB cap", () => {
                var path = Path.GetTempFileName();
                try
                {
                    Throws<IOException>(() => new PreviewResult(path, "image/png", null));
                    File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
                    foreach (var mime in new[] { "audio/wav", "image/png", "video/mp4" })
                    {
                        var response = new McpResponse { id = 1, result = new PreviewResult(path, mime, new { startMs = 250 }) };
                        var blocks = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(response))["result"]["content"];
                        Equal(250, (int)JObject.Parse((string)blocks[0]["text"])["startMs"]);
                        var video = mime == "video/mp4";
                        Equal(video ? "resource" : mime.Split('/')[0], (string)blocks[1]["type"]);
                        var payload = video ? blocks[1]["resource"] : blocks[1];
                        Equal(mime, (string)payload["mimeType"]);
                        Equal("AQID", (string)payload[video ? "blob" : "data"]);
                    }
                    using (var stream = File.OpenWrite(path)) stream.SetLength(2097153);
                    Throws<IOException>(() => new PreviewResult(path, "image/png", null));
                }
                finally { File.Delete(path); }
            });
            Test("AV previews enforce the combined cap and preserve the requested sampling grid", () => {
                var path = Path.GetTempFileName();
                try
                {
                    File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
                    var result = new PreviewResult(path, new[] { path, path }, new { kind = "av" }, 10000, 3000, 6);
                    var blocks = JObject.FromObject(result)["content"];
                    Equal(6, blocks.Count());
                    Equal("audio/wav", (string)blocks[1]["mimeType"]);
                    Equal(10250d, (double)JObject.Parse((string)blocks[2]["text"])["targetSourceMs"]);
                    Equal(750d, (double)JObject.Parse((string)blocks[4]["text"])["targetOffsetMs"]);
                    Equal("image/jpeg", (string)blocks[5]["mimeType"]);
                    using (var stream = File.OpenWrite(path)) stream.SetLength(1048577);
                    Throws<IOException>(() => new PreviewResult(path, new[] { path }, null, 0, 1000, 1));
                }
                finally { File.Delete(path); }
            });
            var blindClip = Environment.GetEnvironmentVariable("CUTIE_TEST_BLIND_CLIP");
            if (!string.IsNullOrEmpty(blindClip))
                Test("FFmpeg AV preview of six-second blind clip including EOF", () => {
                    foreach (var start in new[] { 0, 3000 })
                    {
                        var result = PreviewEncoder.EncodeAv(blindClip, 7, start, 6000, 6, 160);
                        var blocks = JObject.Parse(Newtonsoft.Json.JsonConvert.SerializeObject(result))["content"];
                        int seconds = start == 0 ? 6 : 3;
                        Equal(2 + seconds * 2, blocks.Count());
                        var wav = Convert.FromBase64String((string)blocks[1]["data"]);
                        Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav, 0, 4));
                        Equal(24000, BitConverter.ToInt32(wav, 24));
                        Equal(true, Math.Abs(wav.Length - seconds * 48000) < 2400);
                        for (int i = 0; i < seconds; i++)
                        {
                            var jpeg = Convert.FromBase64String((string)blocks[3 + i * 2]["data"]);
                            Equal(true, jpeg[0] == 0xff && jpeg[1] == 0xd8);
                            Equal(start + 500d + 1000 * i,
                                (double)JObject.Parse((string)blocks[2 + i * 2]["text"])["targetSourceMs"]);
                        }
                    }
                });
            Test("ordered references and one undo scope", () => {
                var host = new FakeHost();
                var batch = Plan("[{'id':'a','tool':'Edit','arguments':{'value':3}}, {'id':'b','tool':'Edit','arguments':{'value':{'$ref':'a#/value'}}}]", host);
                Run(batch); Equal("completed", batch.Result.Status); Equal(1, host.Opened); Equal(1, host.Closed);
                Equal("3,3", string.Join(",", FakeTools.Values));
            });
            Test("preflight rejects all work before an external step", () => {
                Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'Edit','arguments':{'value':1}},{'id':'b','tool':'External'}]"));
                Equal(0, FakeTools.Values.Count);
            });
            Test("staged accepts external tools", () => {
                var plan = Plan("[{'id':'a','tool':'External'}]", mode:"staged"); Run(plan); Equal("completed", plan.Result.Status);
            });
            Test("failed edit keeps partial changes and closes scope once", () => {
                var host = new FakeHost();
                var plan = Plan("[{'id':'a','tool':'Edit','arguments':{'value':1}},{'id':'b','tool':'Fail'},{'id':'c','tool':'Edit','arguments':{'value':2}}]", host);
                Run(plan); Equal("failed", plan.Result.Status); Equal("not_executed", plan.Result.Steps[2].Status);
                Equal("InvalidOperationException", plan.Result.Steps[1].ErrorType); Equal("1,99", string.Join(",", FakeTools.Values)); Equal(1, host.Closed);
                Equal(false, plan.Result.RollbackPerformed);
            });
            Test("continue skips failed dependencies but runs independent steps", () => {
                var plan = Plan("[{'id':'a','tool':'Fail'},{'id':'b','tool':'Edit','arguments':{'value':{'$ref':'a#/value'}}},{'id':'c','tool':'Edit','arguments':{'value':7}}]", onError:"continue");
                Run(plan); Equal("skipped", plan.Result.Steps[1].Status); Equal("succeeded", plan.Result.Steps[2].Status);
            });
            Test("forward references are rejected", () => Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'Edit','arguments':{'value':{'$ref':'b#/value'}}},{'id':'b','tool':'Edit','arguments':{'value':3}}]")));
            Test("duplicate IDs are rejected", () => Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'External'},{'id':'a','tool':'External'}]", mode:"staged")));
            Test("unknown tool and arguments are rejected", () => {
                Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'Missing'}]"));
                Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'Edit','arguments':{'value':1,'typo':3}}]"));
            });
            Test("strict numeric types prevent fractional indices", () => Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'Edit','arguments':{'value':1.2}}]")));
            Test("nested controls are rejected", () => Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'Control'}]", mode:"staged")));
            Test("reference shapes are validated", () => Throws<ArgumentException>(() => Plan("[{'id':'a','tool':'Edit','arguments':{'value':{'$ref':'a#/value','extra':1}}}]")));
            Test("missing output path fails with a useful error", () => {
                var plan = Plan("[{'id':'a','tool':'Edit','arguments':{'value':1}},{'id':'b','tool':'Edit','arguments':{'value':{'$ref':'a#/missing'}}}]");
                Run(plan); Equal("failed", plan.Result.Steps[1].Status);
            });
            Test("cancellation before dispatch creates no undo scope", () => {
                var host = new FakeHost(); var plan = Plan("[{'id':'a','tool':'Edit','arguments':{'value':1}}]", host);
                Run(plan, new CancellationToken(true)); Equal("cancelled", plan.Result.Status); Equal(0, host.Opened); Equal(0, FakeTools.Values.Count);
            });
            Test("cancellation between operations retains one undo", () => {
                var host = new FakeHost(); var source = new CancellationTokenSource();
                var plan = Plan("[{'id':'a','tool':'Edit','arguments':{'value':1}},{'id':'b','tool':'Edit','arguments':{'value':2}}]", host);
                plan.ExecuteRange(0,2,"test",source.Token,()=>source.Cancel()); plan.Finish();
                Equal("cancelled", plan.Result.Status); Equal(1, FakeTools.Values.Count); Equal(1, host.Closed);
            });
            Test("handle resolves current index after insertion", () => {
                var host = new FakeHost();
                var plan = Plan("[{'id':'a','tool':'Edit','arguments':{'value':0},'capture':[{'name':'track','kind':'track','selector':{'trackIndex':{'$ref':'a#/value'}}}]},{'id':'b','tool':'Edit','arguments':{'value':{'$handle':'track','property':'trackIndex'}}}]", host);
                plan.ExecuteRange(0,1,"test",CancellationToken.None,null); host.Index = 4;
                plan.ExecuteRange(1,1,"test",CancellationToken.None,null); plan.Finish(); Equal(4, FakeTools.Values.Last());
            });
            Test("deleted handle fails rather than addressing replacement", () => {
                var host = new FakeHost();
                var plan = Plan("[{'id':'a','tool':'Edit','arguments':{'value':0},'capture':[{'name':'t','kind':'track','selector':{'trackIndex':0}}]},{'id':'b','tool':'Edit','arguments':{'value':{'$handle':'t','property':'trackIndex'}}}]",host);
                plan.ExecuteRange(0,1,"test",CancellationToken.None,null); host.Deleted=true;
                plan.ExecuteRange(1,1,"test",CancellationToken.None,null); plan.Finish(); Equal("failed",plan.Result.Steps[1].Status); Equal(1,FakeTools.Values.Count);
            });
            Test("read-only batches do not open edit scopes", () => {
                var host = new FakeHost(); var plan = Plan("[{'id':'a','tool':'Read'}]",host); Run(plan); Equal(0, host.Opened);
            });
            Test("1000 steps preserve order with one undo", () => {
                var ops = Enumerable.Range(0,1000).Select(i=>new BatchOperation { Id="step"+i,Tool="Edit",Arguments=new JObject { ["value"]=i } }).ToArray();
                var host = new FakeHost(); var plan=new BatchExecutor(Tools,host,ops,"large","single","stop");
                Run(plan); Equal(1000,FakeTools.Values.Count); Equal(999,FakeTools.Values.Last()); Equal(1,host.Opened);
                Throws<ArgumentException>(()=>new BatchExecutor(Tools,host,ops.Concat(new[]{ops[0]}).ToArray(),"large","single","stop"));
            });
            Test("every production tool has execution policy and batch schema", () => {
                var registry=ToolRegistry.Tools.Value;
                Equal(ToolKind.External,registry["render_project"].Kind); Equal(ToolKind.Read,registry["list_track_motion_keyframes"].Kind);
                Equal("array",(string)JObject.FromObject(registry["execute_batch"].InputSchema)["properties"]["operations"]["type"]);
            });
            Test("real batch contract rejects unknown nested properties", () => {
                Throws<Newtonsoft.Json.JsonSerializationException>(()=>ToolRegistry.Tools.Value["execute_batch"].Validate(JObject.Parse("{'operations':[{'id':'a','tool':'list_tracks','typo':true}]}")));
            });
            Test("track duplicate uses the existing edit undo contract", () => {
                var registry=ToolRegistry.Tools.Value;
                Equal(ToolKind.Edit, registry["duplicate_track"].Kind);
                var operation = new BatchOperation { Id="copy", Tool="duplicate_track", Arguments=JObject.Parse("{'trackIndex':0}") };
                var single=new BatchExecutor(registry,new FakeHost(),new[]{operation},"copy","single","stop");
                Equal(1,single.Operations.Length);
                var staged=new BatchExecutor(registry,new FakeHost(),new[]{operation},"copy","staged","stop");
                Equal(1,staged.Operations.Length);
            });
            Test("all business tools accept staged plans", () => {
                foreach(var tool in ToolRegistry.Tools.Value.Values.Where(t=>t.Kind!=ToolKind.Control)) {
                    var schema=JObject.FromObject(tool.InputSchema); var args=new JObject();
                    foreach(var required in (JArray)schema["required"]??new JArray()) {
                        var key=(string)required; var type=(string)schema["properties"][key]["type"];
                        args[key]=type=="string" ? (JToken)new JValue("fixture") : type=="boolean" ? new JValue(false) : new JValue(0);
                    }
                    var plan=new BatchExecutor(ToolRegistry.Tools.Value,new FakeHost(),new[]{new BatchOperation{Id="probe",Tool=tool.Name,Arguments=args}},"coverage","staged","stop");
                    Equal(1,plan.Operations.Length);
                }
            });
            Test("invalid capture is rejected before any editing", () => {
                Throws<ArgumentException>(()=>Plan("[{'id':'a','tool':'Edit','arguments':{'value':1},'capture':[{'name':'bad','kind':'track','selector':{'trackIndex':-1}}]}]"));
                Throws<ArgumentException>(()=>Plan("[{'id':'a','tool':'Edit','arguments':{'value':1},'capture':[{'name':'bad','kind':'effect','selector':{'targetType':'event','trackIndex':0,'effectIndex':0}}]}]"));
                Equal(0,FakeTools.Values.Count);
            });
            Test("resolved capture values are validated", () => {
                var plan=Plan("[{'id':'a','tool':'Edit','arguments':{'value':-1},'capture':[{'name':'bad','kind':'track','selector':{'trackIndex':{'$ref':'a#/value'}}}]}]");
                Run(plan); Equal("failed",plan.Result.Status);
            });
            Test("single precision overflow is rejected", () => {
                Throws<ArgumentException>(()=>ToolRegistry.Tools.Value["set_pan_crop_keyframe"].Validate(JObject.Parse("{'trackIndex':0,'eventIndex':0,'atMs':0,'interpolation':'Linear','moveX':1e100}")));
            });
            Test("Pan/Crop scale is caller-supplied in the existing tool", () => {
                var tool=ToolRegistry.Tools.Value["set_pan_crop_keyframe"];
                Equal(ToolKind.Edit,tool.Kind);
                tool.Validate(JObject.Parse("{'trackIndex':0,'eventIndex':0,'atMs':0,'interpolation':'Hold','scaleX':-1,'scaleY':1}"));
                Equal(false,ToolRegistry.Tools.Value.ContainsKey("scale_pan_crop_keyframe"));
                Throws<ArgumentOutOfRangeException>(()=>new KeyframeTools().SetPanCropKeyframe(0,0,0,"Hold",scaleX:0));
                Throws<ArgumentOutOfRangeException>(()=>new KeyframeTools().SetPanCropKeyframe(0,0,0,"Hold",scaleY:float.NaN));
            });
            Console.WriteLine("PASS: " + _passed + " batch tests"); return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
    private static BatchExecutor Plan(string json, FakeHost host=null,string mode="single",string onError="stop") =>
        new BatchExecutor(Tools,host??new FakeHost(),JArray.Parse(json).ToObject<BatchOperation[]>(),"test",mode,onError);
    private static void Run(BatchExecutor plan,CancellationToken token=default(CancellationToken))
    { plan.ExecuteRange(0,plan.Operations.Length,"test",token,null); plan.Finish(); }
    private static void Test(string name,Action action) { FakeTools.Values.Clear(); action(); _passed++; Console.WriteLine("PASS " + name); }
    private static void Equal<T>(T expected,T actual) { if(!Equals(expected,actual)) throw new Exception("Expected "+expected+", got "+actual); }
    private static void Throws<T>(Action action) where T:Exception
    { try { action(); } catch(T) {return;} throw new Exception("Expected "+typeof(T).Name); }

    public sealed class FakeTools
    {
        internal static readonly List<int> Values=new List<int>();
        [ToolExecution(ToolKind.Edit)] public object Edit(int value) { Values.Add(value); return new {value}; }
        [ToolExecution(ToolKind.Edit)] public object Fail() { Values.Add(99); throw new InvalidOperationException("Injected failure after an edit"); }
        [ToolExecution(ToolKind.Read)] public object Read() => new {count=Values.Count};
        [ToolExecution(ToolKind.External)] public object External() => new {ok=true};
        [ToolExecution(ToolKind.Control)] public object Control() => null;
    }
    private sealed class FakeHost:IBatchHost
    {
        internal int Opened,Closed,Index;
        internal bool Deleted;
        public IDisposable BeginUndo(string label) { Opened++; return new Scope(()=>Closed++); }
        public object Capture(string kind,JObject selector) => new object();
        public JToken ResolveHandle(object handle,string property)
        { if(Deleted) throw new InvalidOperationException("deleted"); return new JValue(Index); }
    }
    private sealed class Scope:IDisposable
    { private readonly Action _close; internal Scope(Action close) {_close=close;} public void Dispose()=>_close(); }
}
