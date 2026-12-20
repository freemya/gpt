using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace GptLocal.AgentDesktop;
internal sealed class LocalAgentService
{
    private const int MinChunk=4096, MaxChunk=131072;
    private readonly string stateDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"GPTLocalAgent");
    private int chunk=32768;
    public string Root { get; private set; } = @"D:\GPT";
    public LocalAgentService()
    {
        Directory.CreateDirectory(stateDir);
        try { var n=JsonNode.Parse(File.ReadAllText(Path.Combine(stateDir,"settings.json"))); var r=n?["root"]?.GetValue<string>(); if(!string.IsNullOrWhiteSpace(r)&&Directory.Exists(r)) Root=Path.GetFullPath(r); chunk=Math.Clamp(n?["chunk_bytes"]?.GetValue<int>()??chunk,MinChunk,MaxChunk); } catch {}
        Directory.CreateDirectory(Root);
    }
    public void SetRoot(string p) { Root=Path.GetFullPath(p); Directory.CreateDirectory(Root); Save(); }
    private void Save()=>File.WriteAllText(Path.Combine(stateDir,"settings.json"),JsonSerializer.Serialize(new{root=Root,chunk_bytes=chunk}));
    public string Protocol => "你是 ChatGPT 网页中的电脑协作助手。本地工作根目录："+Root+@"
当需要本机文件或命令操作时，输出一个独立代码块，语言为 local-agent-task，内容为单个 JSON 对象。示例代码块的围栏请使用三个反引号，语言标记 local-agent-task。
支持：
list_directory: {""type"":""list_directory"",""path"":""相对路径""}
read_file: {""type"":""read_file"",""path"":""相对路径"",""offset"":0,""max_bytes"":32768}
write_file: {""type"":""write_file"",""path"":""相对路径"",""content"":""完整文本"",""overwrite"":true}
run_powershell: {""type"":""run_powershell"",""command"":""命令""}
run_cmd: {""type"":""run_cmd"",""command"":""命令""}
只能使用根目录内相对路径。大文件按字节偏移分段读取，结果含 next_offset 和 eof，未结束时继续读取下一段。一次输出一个任务，等待真实执行结果后再继续。写文件和命令需要用户确认。";
    private string Safe(string rel)
    {
        if(string.IsNullOrWhiteSpace(rel)||Path.IsPathRooted(rel)) throw new InvalidOperationException("只允许根目录内的相对路径");
        string full=Path.GetFullPath(Path.Combine(Root,rel)), prefix=Root.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        if(!full.Equals(Root,StringComparison.OrdinalIgnoreCase)&&!full.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("路径越过工作根目录");
        string cur=Root;
        if((File.GetAttributes(cur)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException("工作根目录不能是 junction 或符号链接");
        foreach(var part in Path.GetRelativePath(Root,full).Split(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)) { if(part is "" or ".") continue; cur=Path.Combine(cur,part); if((File.Exists(cur)||Directory.Exists(cur))&&(File.GetAttributes(cur)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException("路径含 junction 或符号链接，已阻止"); }
        return full;
    }
    public async Task<string> RunAsync(JsonObject task,Func<string,bool> confirm,CancellationToken ct)
    {
        string type=task["type"]?.GetValue<string>()??"", rel=task["path"]?.GetValue<string>()??"";
        if(type=="list_directory") { string d=Safe(rel); if(!Directory.Exists(d)) return "目录不存在"; var items=Directory.EnumerateFileSystemEntries(d).Take(300).Select(p=>new{name=Path.GetFileName(p),kind=Directory.Exists(p)?"directory":"file",bytes=File.Exists(p)?new FileInfo(p).Length:(long?)null}); return JsonSerializer.Serialize(new{path=rel,items}); }
        if(type=="read_file")
        {
            string f=Safe(rel); if(!File.Exists(f)) return "文件不存在"; var info=new FileInfo(f); long offset=Math.Max(0,task["offset"]?.GetValue<long>()??0); int size=Math.Clamp(task["max_bytes"]?.GetValue<int>()??chunk,MinChunk,MaxChunk); if(offset>info.Length)return "offset 超出文件长度";
            byte[] data=new byte[(int)Math.Min(size,info.Length-offset)]; await using(var s=new FileStream(f,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){s.Position=offset;int n=await s.ReadAsync(data,ct);if(n!=data.Length)Array.Resize(ref data,n);}
            string text; while(true){try{text=new UTF8Encoding(false,true).GetString(data);break;}catch(DecoderFallbackException) when(data.Length>0){Array.Resize(ref data,data.Length-1);}}
            long next=offset+data.Length; chunk=Math.Min(MaxChunk,(int)(chunk*1.12));Save();return JsonSerializer.Serialize(new{path=rel,file_bytes=info.Length,offset,bytes_read=data.Length,next_offset=next,eof=next>=info.Length,suggested_next_chunk_bytes=chunk,content=text});
        }
        if(type=="write_file")
        {
            string f=Safe(rel), content=task["content"]?.GetValue<string>()??""; bool overwrite=task["overwrite"]?.GetValue<bool>()??false; int bytes=Encoding.UTF8.GetByteCount(content);
            if(bytes>1048576)return "单次写入上限 1 MB，请拆分任务";if(File.Exists(f)&&!overwrite)return "目标文件存在，未明确 overwrite=true";
            if(!confirm($"写入文件：{f}\n字节数：{bytes}\n覆盖前会创建备份。"))return "用户取消写入";
            Directory.CreateDirectory(Path.GetDirectoryName(f)!);if(File.Exists(f))File.Copy(f,f+".bak-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"),false);
            string tmp=f+".tmp-"+Guid.NewGuid().ToString("N");await File.WriteAllTextAsync(tmp,content,new UTF8Encoding(false),ct);if(File.Exists(f))File.Replace(tmp,f,null);else File.Move(tmp,f);return $"写入成功：{rel}，{bytes} 字节";
        }
        if(type=="run_cmd"||type=="run_powershell")
        {
            string cmd=task["command"]?.GetValue<string>()??"";if(string.IsNullOrWhiteSpace(cmd))return "命令为空";if(!confirm($"将在 {Root} 执行以下命令：\n\n{cmd}"))return "用户取消命令";
            var psi=new ProcessStartInfo(type=="run_cmd"?"cmd.exe":"powershell.exe"){WorkingDirectory=Root,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true};
            if(type=="run_cmd"){psi.ArgumentList.Add("/d");psi.ArgumentList.Add("/s");psi.ArgumentList.Add("/c");psi.ArgumentList.Add(cmd);}else{foreach(var a in new[]{"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-Command",cmd})psi.ArgumentList.Add(a);}
            using var p=new Process{StartInfo=psi};p.Start();using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try{var o=p.StandardOutput.ReadToEndAsync(timeout.Token);var e=p.StandardError.ReadToEndAsync(timeout.Token);await p.WaitForExitAsync(timeout.Token);string output=await o+"\n"+await e;if(output.Length>32000)output=output[..32000]+"\n[输出截断]";return JsonSerializer.Serialize(new{exit_code=p.ExitCode,output});}catch(OperationCanceledException){try{p.Kill(true);}catch{}return "命令超时或取消，进程已终止";}
        }
        return "不支持的任务类型："+type;
    }
}