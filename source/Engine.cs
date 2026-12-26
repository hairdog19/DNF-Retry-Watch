using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string,object>;
[assembly: AssemblyTitle("던파 재도전 알리미")]
[assembly: AssemblyProduct("DNF Retry Watch")]
[assembly: AssemblyVersion("1.2.0.0")]

public static class Engine {
    internal static readonly string Root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DNFRetryWatch");
    static readonly string ObsDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"obs-studio");
    static readonly string Scenes=Path.Combine(ObsDir,@"basic\scenes");
    static readonly string Config=Path.Combine(Root,"config.json"), Baseline=Path.Combine(Root,"baseline.json"),
        Script=Path.Combine(Root,"RetryWatch.lua"), State=Path.Combine(Root,"status.json"), Backups=Path.Combine(Root,"backups");
    static readonly Encoding Utf=new UTF8Encoding(false,true);
    static string Sound {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),@"Media\chord.wav").Replace('\\','/');}}
    static D Json(string f){return new JavaScriptSerializer().DeserializeObject(File.ReadAllText(f,Utf)) as D;}
    static string Str(D d,string key){object v;return d!=null&&d.TryGetValue(key,out v)?Convert.ToString(v):"";}
    static int Num(D d,string key,int def){int x;return Int32.TryParse(Str(d,key),out x)?x:def;}
    static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
    static string Id(){return DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6);}
    static void Atomic(string file,byte[] data){
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        string temp=file+"."+Id()+".tmp";
        File.WriteAllBytes(temp,data);
        try{
            if(File.Exists(file))File.Replace(temp,file,null);else File.Move(temp,file);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
    static void Save(string name,D obj){Atomic(name,Utf.GetBytes(new JavaScriptSerializer().Serialize(obj)));}
    static string Backup(string f,string prefix){
        Directory.CreateDirectory(Backups);string file=Path.Combine(Backups,prefix+"-"+Id()+Path.GetExtension(f));
        File.Copy(f,file);
        if(!File.ReadAllBytes(f).SequenceEqual(File.ReadAllBytes(file)))throw new IOException("백업 불일치로 작업을 중단했습니다.");
        return file;
    }
    static D Load(){return File.Exists(Config)?Json(Config):new D{{"source","던파"},{"enabled",true},{"delay",5},{"repeat",1},{"db",0},{"test",""},{"sound",Sound}};}
    static int Clamp(int x,int min,int max){return Math.Min(max,Math.Max(min,x));}
    public static int[] ReadOptions(){D cfg=Load();return new[]{Clamp(Num(cfg,"delay",5),1,60),Clamp(Num(cfg,"repeat",1),1,60),Clamp(Num(cfg,"db",0),-30,0)};}
    public static void Options(int delay,int repeat,int db){
        D cfg=Load();cfg["delay"]=Clamp(delay,1,60);cfg["repeat"]=Clamp(repeat,1,60);cfg["db"]=Clamp(db,-30,0);
        Save(Config,cfg);
    }
    static void Closed(){if(Deps.IsObsRunning())throw new InvalidOperationException("OBS가 실행 중입니다. 방송·녹화를 마치고 OBS를 정상 종료한 뒤 다시 시도하세요.");}
    static void Installed(){if(!File.Exists(Baseline)||!File.Exists(Script))throw new InvalidOperationException("먼저 ‘자동 설치 및 설정’을 선택해 주세요.");}
    static bool Fresh(){return File.Exists(State)&&(DateTime.UtcNow-File.GetLastWriteTimeUtc(State)).TotalSeconds<5;}
    static D Last(){
        for(int n=0;n<4;n++){
            try{D result=Json(State);if(result!=null)return result;}
            catch(ArgumentException){}catch(IOException){}
            Thread.Sleep(30);
        }return new D();
    }
    public static void Test(){
        Installed();
        if(!Deps.IsObsRunning()||!Fresh()||Str(Last(),"state")=="unloaded")throw new InvalidOperationException("감지 시작을 누른 뒤 OBS 연결을 기다려 주세요.");
        D cfg=Load();cfg["test"]=Guid.NewGuid().ToString("N");Save(Config,cfg);
    }
    static void Launch(){
        if(Deps.IsObsRunning())return;
        string exe=Deps.FindObs();
        if(exe==null)throw new IOException("OBS가 없습니다. 자동 설치 및 설정을 실행해 주세요.");
        string title=Str(Json(Baseline),"collection");
        if(title.Contains("\"")||title.Contains("\r")||title.Contains("\n"))throw new IOException("OBS에서 대상 장면 모음을 직접 열어 주세요.");
        var psi=new ProcessStartInfo(exe,"--collection \""+title+"\""){WorkingDirectory=Path.GetDirectoryName(exe),UseShellExecute=false};
        if(!Deps.IsObsRunning()){using(Process p=Process.Start(psi)){if(p==null)throw new IOException("OBS를 실행하지 못했습니다.");}}
    }
    public static void Enable(bool value){
        Installed();D d=Load();
        if(!File.Exists(Config)||!Same(Str(d,"enabled"),value.ToString())){
            d["enabled"]=value;Save(Config,d);
        }
        if(value)Launch();
    }
    static string SceneFile(){
        if(!Directory.Exists(Scenes))return Path.Combine(Scenes,"DNF_Retry.json");
        foreach(string f in new[]{"user.ini","global.ini"}){
            string path=Path.Combine(ObsDir,f);if(!File.Exists(path))continue;
            foreach(string line in File.ReadAllLines(path,Utf)){
                if(!line.StartsWith("SceneCollectionFile=",StringComparison.OrdinalIgnoreCase))continue;
                string file=line.Substring(line.IndexOf('=')+1).Trim().Trim('"');
                if(String.IsNullOrEmpty(file)||file!=Path.GetFileName(file))continue;
                if(!file.EndsWith(".json",StringComparison.OrdinalIgnoreCase))file+=".json";
                path=Path.Combine(Scenes,file);
                if(File.Exists(path))return path;
            }
        }
        string[] files=Directory.GetFiles(Scenes,"*.json");
        if(files.Length==0)return Path.Combine(Scenes,"DNF_Retry.json");
        if(files.Length==1)return files[0];
        throw new IOException("OBS에서 대상 장면 모음을 열고 정상 종료한 뒤 다시 시도하세요.");
    }
    static byte[] Resource(){
        using(var f=Assembly.GetExecutingAssembly().GetManifestResourceStream("RetryWatch.lua"))
        using(var b=new MemoryStream()){f.CopyTo(b);return b.ToArray();}
    }
    static void DeployManager(){
        string me=Assembly.GetExecutingAssembly().Location;
        string target=Path.Combine(Root,"DNFRetryWatch.exe");
        if(!Same(me,target)&&(!File.Exists(target)||!File.ReadAllBytes(target).SequenceEqual(File.ReadAllBytes(me))))
            Atomic(target,File.ReadAllBytes(me));
        string desk=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if(String.IsNullOrWhiteSpace(desk))throw new IOException("바탕화면 경로를 확인할 수 없습니다.");
        string link=Path.Combine(desk,"던파 재도전 알리미.lnk");
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic item=shell.CreateShortcut(link);
        if(File.Exists(link)&&!Same((string)item.TargetPath,target))throw new IOException("같은 이름의 다른 바로가기가 있습니다. 기존 바로가기를 보존했습니다.");
        item.TargetPath=target;item.Arguments="--start";item.WorkingDirectory=Root;
        item.IconLocation=target+",0";item.Description="비밀상점 안내창과 재도전 비활성 알림";item.Save();
    }

    static void LocalFile(string path,string parent){
        if(!Same(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFullPath(parent))||
           !Same(Path.GetExtension(path),".json")||(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0))
            throw new IOException("OBS 설정 또는 백업 경로를 확인해 주세요.");
    }
    static void Commit(string f,string prior,string data){
        Closed();
        if((prior==null && File.Exists(f)) ||(prior!=null && File.ReadAllText(f,Utf)!=prior))
            throw new IOException("작업 중 장면 설정이 변경되어 저장을 중단했습니다.");
        if(prior!=data)Atomic(f,Utf.GetBytes(data));
    }
    public static void Setup(Action<string> progress){
        if(Deps.IsObsRunning()){
            if(File.Exists(Baseline)&&File.Exists(Script)&&Fresh()&&Str(Last(),"version")=="1.2"&&
               File.ReadAllBytes(Script).SequenceEqual(Resource())&&Deps.HasSwitcher(Deps.FindObs())){
                DeployManager();Enable(true);return;
            }
            Closed();
        }
        if(!File.Exists(Sound))throw new IOException("Windows Media 폴더에서 chord.wav를 찾지 못했습니다.");
        string exe=Deps.FindObs();
        if(Deps.IsPortable(exe))throw new IOException("포터블 OBS는 자동 설정 대상에서 제외됩니다. 설치형 OBS를 사용해 주세요.");
        Deps.Ensure(exe,progress);
        Closed();
        string file=SceneFile();LocalFile(file,Scenes);
        D history=File.Exists(Baseline)?Json(Baseline):null;
        if(history!=null&&!Same(file,Str(history,"scene")))throw new IOException("이전 설정이 다른 장면 모음에 있습니다. 기존 연동을 복구한 뒤 다시 시도하세요.");
        progress("대상 장면과 던파 윈도우 캡처를 확인합니다.");
        string raw=File.Exists(file)?File.ReadAllText(file,Utf):null;
        string source,title,newSource,newScene;
        string result=Scene.Patch(raw,Script,out source,out title,out newSource,out newScene);
        progress("현재 구성을 백업하고 알림을 연결합니다.");
        Directory.CreateDirectory(Backups);
        string backup=raw==null?"":Backup(file,"before");
        if(history==null)history=new D{{"scene",file},{"backup",backup},{"created",raw==null},
            {"newSource",newSource},{"newScene",newScene}};
        if(newSource.Length>0){history["newSource"]=newSource;history["newScene"]=newScene;}
        history["collection"]=title;history["source"]=source;
        D cfg=Load();cfg["enabled"]=true;cfg["source"]=source;cfg["sound"]=Sound;cfg.Remove("qa");
        if(File.Exists(Script))Backup(Script,"detector");
        if(File.Exists(Config))Backup(Config,"config");
        DeployManager();
        Atomic(Script,Resource());Save(Config,cfg);
        Save(Baseline,history);
        Commit(file,raw,result);
        progress("OBS를 시작합니다. 처음 실행한다면 초기 마법사를 마쳐 주세요.");
        Launch();
    }
    public static void Restore(Action<string> progress){
        Closed();
        if(!File.Exists(Baseline))throw new IOException("이 계정에 연결된 설치 백업이 없습니다.");
        D b=Json(Baseline);
        string file=Str(b,"scene"),backup=Str(b,"backup");LocalFile(file,Scenes);
        if(backup.Length>0)LocalFile(backup,Backups);
        else if(!Same(Str(b,"created"),"True"))throw new IOException("원본 백업을 찾지 못했습니다.");
        progress("복구 전 장면 모음을 별도 백업합니다.");
        string current=File.ReadAllText(file,Utf);
        string old=backup.Length==0?null:File.ReadAllText(backup,Utf);
        string result=Scene.Revert(current,old,Script,Str(b,"newSource"),Str(b,"newScene"));
        Backup(file,"before-restore");
        Commit(file,current,result);
        File.Move(Baseline,Path.Combine(Backups,"restored-"+Id()+".json"));
        D cfg=Load();cfg["enabled"]=false;Save(Config,cfg);
    }
    public static string[] Status(){
        if(!File.Exists(Baseline)||!File.Exists(Script)){
            return new[]{ "알리미 연결 대기",Deps.FindObs()==null?"OBS Studio 설치 필요":"기존 OBS Studio 확인","설치 필요","‘자동 설치 및 설정’을 눌러 주세요. 이미 설치된 OBS와 플러그인은 재사용합니다."};
        }
        string name=Str(Json(Baseline),"collection");
        if(!Deps.IsObsRunning())return new[]{"OBS가 꺼져 있습니다",name+"  ·  감지 중지","OBS 꺼짐","‘감지 시작’을 누르면 OBS를 실행하고 등록한 장면 모음에서 감지합니다."};
        D s=Fresh()?Last():null;
        string key=Str(s,"state");
        if(key==""||key=="unloaded")return new[]{"OBS 연결 대기",name+"  ·  응답 대기","연결 대기","OBS 초기화가 끝나면 장면 모음 ‘"+name+"’과 도구 → 스크립트에서 RetryWatch.lua를 확인하세요."};
        string info=Str(s,"source")+"   ·   "+Num(s,"width",0)+" × "+Num(s,"height",0)+"   ·   "+File.GetLastWriteTime(State).ToString("HH:mm:ss");
        string normal="비밀상점 진행 불가 안내는 즉시, 회색 재도전은 "+Num(s,"delay",5)+"초 후 알립니다. 창을 닫아도 OBS가 켜져 있으면 감지는 계속됩니다.";
        switch(key){
            case "shop":return new[]{"비밀상점 안내창",info,"알림 중","비밀상점 안내창을 직접 확인해 주세요. 안내창이 사라지고 재도전 제한도 없으면 알림을 멈춥니다."};
            case "alarm":return new[]{"재도전 비활성",info,"알림 중","재도전이 회색입니다. 남은 피로도와 종말의 계시 등을 직접 확인하세요."};
            case "countdown":return new[]{"재도전 비활성  "+Str(s,"seconds")+" / "+Str(s,"delay")+"초",info,"확인 중","회색 상태가 이어지는 동안 시간을 잽니다. 금색으로 바뀌면 초기화됩니다."};
            case "ready":return new[]{"재도전 가능",info,"정상",normal};
            case "outside":return new[]{"종료 메뉴 대기",info,"정상",normal};
            case "paused":return new[]{"감지가 꺼져 있습니다",Str(s,"source")+"   ·   "+name,"일시 중지","다시 사용하려면 ‘감지 시작’을 누르세요."};
            case "missing":return new[]{"대상 소스 확인",Str(s,"source")+"   ·   "+name,"캡처 대기","던파 윈도우 캡처가 없거나 이름이 바뀌었습니다. OBS를 종료한 뒤 자동 설정을 다시 실행하세요."};
            case "lost":return new[]{"게임 화면 대기",info,"캡처 대기","던파를 창 모드로 열고 OBS에서 화면이 갱신되는지 확인하세요. 게임 창을 최소화하면 캡처가 멈출 수 있습니다."};
            case "error":return new[]{"감지 오류",info,"오류",Str(s,"detail")};
            default:return new[]{"메뉴 식별 대기",info,"확인 중","화면이 가려졌거나 글자색이 불분명하면 대기합니다."};
        }
    }
    [STAThread]
    static int Main(string[] args){
        bool first;
        using(var single=new Mutex(true,@"Local\DNFRetryWatch-Manager-12",out first)){
            if(!first)return 0;
            try{

                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                using(var panel=new WatchPanel()){
                    if(args.Length==1&&args[0]=="--start"&&File.Exists(Baseline))
                        panel.Shown+=delegate{panel.StartWatching();};
                    Application.Run(panel);
                }
                return 0;
            }catch(Exception ex){MessageBox.Show(ex.Message,"던파 재도전 알리미",MessageBoxButtons.OK,MessageBoxIcon.Warning);return 1;}
            finally{single.ReleaseMutex();}
        }
    }
}
