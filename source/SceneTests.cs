// Stand-alone tests. No OBS service is required or contacted.
using System;
using System.IO;
using System.Web.Script.Serialization;
using D=System.Collections.Generic.Dictionary<string,object>;
class SceneTests
{
    const string path=@"C:\Local\한글 폴더\RetryWatch.lua";
    static JavaScriptSerializer j=new JavaScriptSerializer();
    static D obj(string s) {return (D)j.DeserializeObject(s);}
    static D mod(D d) {return (D)d["modules"];}
    static D macro(D d) {return (D)((object[])((D)mod(d)["advanced-scene-switcher"])["macros"])[0];}
    static int count(D d) {return ((object[])d["sources"]).Length;}
    static void Assert(bool condition,string label) {if (!condition) throw new Exception(label);Console.WriteLine("OK " + label);}
    static void Main(string[] args)
    {
        string a,b,c,d,e,f,g,h;
        string fresh=Scene.Patch(null,path,out a,out b,out c,out d);
        Assert(a=="던파"&&b=="DNF Retry"&&count(obj(fresh))==2&&c!=d,"new collection");
        string repeat=Scene.Patch(fresh,path.Replace('\\','/'),out e,out f,out g,out h);
        Assert(repeat==fresh&&g==""&&h=="","repeated setup");
        var keep=obj(Scene.Revert(repeat,null,path,c,d));
        Assert(count(keep)==2&&!keep.ContainsKey("modules"),"retain only scene");
        string conflict="{\"name\":\"obs\",\"sources\":[{\"id\":\"scene\",\"name\":\"main\"},{\"id\":\"window_capture\",\"name\":\"던파\",\"settings\":{\"window\":\"x:y:other.exe\"}}],\"current_scene\":\"main\",\"modules\":{\"scripts-tool\":[{\"path\":\"other.lua\"}]}}";
        var patch=Scene.Patch(conflict,path,out a,out b,out c,out d);
        Assert(a=="던파 (2)"&&count(obj(patch))==4&&(string)obj(patch)["current_scene"]=="main","name collision");
        var reverted=obj(Scene.Revert(patch,conflict,path,c,d));
        Assert(count(reverted)==2&&((object[])mod(reverted)["scripts-tool"]).Length==1,"revert added nodes and retain other script");
        if(args.Length==0)return;
        var input=File.ReadAllText(args[0]);
        string applied=Scene.Patch(input,path,out a,out b,out c,out d);
        Assert(a=="던파"&&c==""&&d==""&&(bool)macro(obj(applied))["pause"],"target old paused");
        Assert(applied==Scene.Patch(applied,path,out e,out f,out g,out h),"no duplicate on old installation");
        var restored=Scene.Revert(applied,input,path,c,d);
        Assert(restored==j.Serialize(obj(input)),"prior settings restored");
        var different=obj(input);
        macro(different)["name"]="custom";
        var custom=obj(Scene.Patch(j.Serialize(different),path,out a,out b,out c,out d));
        Assert(!(bool)macro(custom)["pause"],"different macro untouched");
    }
}
