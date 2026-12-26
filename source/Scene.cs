// OBS scene collection, in-memory only. File ownership, backups and OBS lifecycle live in Engine.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string,object>;

public static class Scene
{
    const string Scripts = "scripts-tool";
    const string Window = "Dungeon & Fighter:Dungeon & Fighter:DNF.exe";
    const string SceneName = "던파 재도전 감지";
    static JavaScriptSerializer Serializer()
    {
        return new JavaScriptSerializer { MaxJsonLength = 128 * 1024 * 1024, RecursionLimit = 256 };
    }
    static D Parse(string json)
    {
        D d = Serializer().DeserializeObject(json) as D;
        if (d == null || String.IsNullOrWhiteSpace(Text(d, "name")) || !(Value(d, "sources") is object[]))
            throw new InvalidDataException("OBS 장면 모음의 이름과 소스 목록을 확인할 수 없습니다.");
        return d;
    }
    static object Value(D d, string key)
    {
        object v;
        return d != null && d.TryGetValue(key, out v) ? v : null;
    }
    static string Text(D d, string key) { return Value(d,key) as string ?? ""; }
    static D Child(D d, string key) { return Value(d,key) as D; }
    static object[] List(D d, string key)
    {
        object v = Value(d,key);
        if (v == null) return new object[0];
        object[] a = v as object[];
        if (a == null) throw new InvalidDataException("지원하지 않는 OBS 목록 형식입니다. " + key);
        return a;
    }
    static bool Same(string a, string b)
    {
        return String.Equals(a.Replace('\\','/'),b.Replace('\\','/'),StringComparison.OrdinalIgnoreCase);
    }
    static bool Ours(object script, string path)
    {
        return Same(Text(script as D,"path"),path);
    }
    static bool IsGame(D d)
    {
        return Text(d,"id") == "window_capture" && !String.IsNullOrWhiteSpace(Text(d,"name")) &&
            Text(Child(d,"settings"),"window").EndsWith(":DNF.exe",StringComparison.OrdinalIgnoreCase);
    }
    static IEnumerable<D> Legacy(D doc,string target)
    {
        D sw = Child(Child(doc,"modules"),"advanced-scene-switcher");
        foreach (D m in List(sw,"macros").OfType<D>())
        {
            if (Text(m,"name") != "던파 진행 정지" || List(m,"elseActions").Length != 0) continue;
            object[] cond = List(m,"conditions"), act = List(m,"actions");
            if (cond.Length != 1 || act.Length != 1) continue;
            D c = cond[0] as D, a = act[0] as D;
            if (Text(c,"id") != "video" || !Object.Equals(Value(c,"condition"),2) ||
                Text(Child(Child(c,"videoInputData"),"source"),"name") != target ||
                Text(a,"id") != "play_audio" ||
                !Text(a,"filePath").Replace('\\','/').EndsWith("/Media/chord.wav",StringComparison.OrdinalIgnoreCase))
                continue;
            yield return m;
        }
    }
    static string Unused(HashSet<string> names,string prefix)
    {
        string candidate = prefix;
        for(int i=2; !names.Add(candidate); ++i) candidate = prefix+" ("+i+")";
        return candidate;
    }
    static D Pair(double x,double y) { return new D { {"x",x},{"y",y} }; }
    static D NewSource(string name,string id,string uuid,D settings)
    {
        return new D { {"name",name},{"uuid",uuid},{"id",id},{"versioned_id",id},{"settings",settings},
            {"enabled",true},{"muted",false},{"volume",1.0},{"mixers",0},{"private_settings",new D()} };
    }
    public static string Patch(string inputJsonOrNull,string scriptPath,out string source,out string collection,
                               out string newSourceUuid,out string newSceneUuid)
    {
        if (String.IsNullOrWhiteSpace(scriptPath)) throw new ArgumentException("스크립트 경로가 필요합니다.");
        D doc = inputJsonOrNull == null ?
            new D { {"name","DNF Retry"},{"sources",new object[0]},{"version",2},{"groups",new object[0]} } :
            Parse(inputJsonOrNull);
        collection = Text(doc,"name");
        newSourceUuid = newSceneUuid = "";
        var all = List(doc,"sources").ToList();
        var nodes = all.OfType<D>().ToArray();
        var capture = nodes.Where(IsGame).OrderByDescending(d => Text(d,"name")=="던파").FirstOrDefault();
        if (capture != null)
        {
            source = Text(capture,"name");
            foreach (D old in Legacy(doc,source)) { old["pause"]=true; old["pauseSaveBehavior"]=0; }
        }
        else
        {
            var names = new HashSet<string>(nodes.Concat(List(doc,"groups").OfType<D>()).Select(d => Text(d,"name")),
                StringComparer.OrdinalIgnoreCase);
            source = Unused(names,"던파");
            string name = Unused(names,SceneName);
            newSourceUuid = Guid.NewGuid().ToString("D");
            newSceneUuid = Guid.NewGuid().ToString("D");
            var win = new D { {"window",Window},{"method",2},{"priority",1},{"cursor",false},{"compatibility",true} };
            all.Add(NewSource(source,"window_capture",newSourceUuid,win));
            var item = new D { {"name",source},{"source_uuid",newSourceUuid},{"id",1},{"visible",true},{"locked",true},
                {"align",5},{"bounds_type",2},{"bounds_align",0},{"bounds",Pair(1920,1080)},{"scale_ref",Pair(1920,1080)},
                {"scale",Pair(1,1)},{"pos",Pair(0,0)},{"scale_rel",Pair(1,1)},{"pos_rel",Pair(-16.0/9,-1)},
                {"bounds_rel",Pair(32.0/9,2)} };
            var settings = new D { {"id_counter",1},{"custom_size",false},{"items",new object[]{item}} };
            all.Add(NewSource(name,"scene",newSceneUuid,settings));
            doc["sources"]=all.ToArray();
            var order=List(doc,"scene_order").ToList();
            if (order.Count == 0)
                foreach(D d in nodes.Where(d=>Text(d,"id")=="scene")) order.Add(new D{{"name",Text(d,"name")}});
            order.Add(new D{{"name",name}});
            doc["scene_order"]=order.ToArray();
            if (!nodes.Any(d=>Text(d,"id")=="scene")) doc["current_scene"]=doc["current_program_scene"]=name;
        }
        if (!doc.ContainsKey("modules")) doc["modules"]=new D();
        D mods=Child(doc,"modules");
        if (mods==null) throw new InvalidDataException("OBS 모듈 설정을 확인할 수 없습니다.");
        var scripts=List(mods,Scripts).ToList();
        bool found=false;
        for (int n=0;n<scripts.Count;n++)
        {
            if (!Ours(scripts[n],scriptPath)) continue;
            if (found) scripts.RemoveAt(n--);
            else found=true;
        }
        if (!found) scripts.Add(new D{{"path",scriptPath.Replace('\\','/')},{"settings",new D()}});
        mods[Scripts]=scripts.ToArray();
        return Serializer().Serialize(doc);
    }
    static bool HasRef(D doc,D capture,D scene)
    {
        foreach (D d in List(doc,"sources").Concat(List(doc,"groups")).OfType<D>())
        {
            if (d==scene || (Text(d,"id")!="scene" && Text(d,"id")!="group")) continue;
            foreach(D item in List(Child(d,"settings"),"items").OfType<D>())
                if (Text(item,"source_uuid")==Text(capture,"uuid") || Text(item,"source_uuid")==Text(scene,"uuid") ||
                     Text(item,"name")==Text(capture,"name") || Text(item,"name")==Text(scene,"name")) return true;
        }
        return false;
    }
    static void UndoAdded(D doc,string capId,string sceneId)
    {
        if (String.IsNullOrEmpty(capId) || String.IsNullOrEmpty(sceneId)) return;
        object[] all=List(doc,"sources");
        D capture=all.OfType<D>().FirstOrDefault(d=>Text(d,"uuid")==capId && IsGame(d));
        D scene=all.OfType<D>().FirstOrDefault(d=>Text(d,"uuid")==sceneId && Text(d,"id")=="scene");
        if (capture==null || scene==null || !all.OfType<D>().Any(d=>Text(d,"id")=="scene" && d!=scene)) return;
        string name=Text(scene,"name");
        object[] items=List(Child(scene,"settings"),"items");
        // Never leave an empty collection, remove a selected scene, or break a later reference.
        if (name==Text(doc,"current_scene") || name==Text(doc,"current_program_scene") ||
            !name.StartsWith(SceneName,StringComparison.Ordinal) || !Text(capture,"name").StartsWith("던파",StringComparison.Ordinal) ||
            Text(Child(capture,"settings"),"window")!=Window || items.Length!=1 ||
            Text(items[0] as D,"source_uuid")!=capId || List(capture,"filters").Length!=0 ||
            List(scene,"filters").Length!=0 || HasRef(doc,capture,scene)) return;
        doc["sources"]=all.Where(x=>x!=capture && x!=scene).ToArray();
        if (doc.ContainsKey("scene_order"))
            doc["scene_order"]=List(doc,"scene_order").Where(x=>Text(x as D,"name")!=name).ToArray();
    }
    public static string Revert(string currentJson,string oldJsonOrNull,string scriptPath,string newSourceUuid,string newSceneUuid)
    {
        D doc=Parse(currentJson);
        D old=oldJsonOrNull==null ? new D() : Parse(oldJsonOrNull);
        D mods=Child(doc,"modules"), prev=Child(old,"modules");
        if (mods!=null && mods.ContainsKey(Scripts))
        {
            var scripts=List(mods,Scripts).Where(x=>!Ours(x,scriptPath)).ToList();
            var original=List(prev,Scripts).FirstOrDefault(x=>Ours(x,scriptPath));
            if (original!=null) scripts.Add(original);
            if (scripts.Count==0 && Value(prev,Scripts)==null) mods.Remove(Scripts);
            else mods[Scripts]=scripts.ToArray();
            if (mods.Count==0 && prev==null) doc.Remove("modules");
        }
        D prior=List(old,"sources").OfType<D>().Where(IsGame).OrderByDescending(d=>Text(d,"name")=="던파").FirstOrDefault();
        if (prior!=null)
        {
            string target=Text(prior,"name");
            var before=Legacy(old,target).ToArray();
            var after=Legacy(doc,target).ToArray();
            if (before.Length==after.Length)
                for (int i=0;i<before.Length;i++)
                    foreach (string key in new[]{"pause","pauseSaveBehavior"})
                        if (before[i].ContainsKey(key)) after[i][key]=before[i][key];
                        else after[i].Remove(key);
        }
        UndoAdded(doc,newSourceUuid,newSceneUuid);
        return Serializer().Serialize(doc);
    }
}
