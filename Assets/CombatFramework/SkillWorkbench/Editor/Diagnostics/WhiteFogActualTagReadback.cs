using System;
using System.IO;
using System.Linq;
using System.Reflection;
using SoftKitty;
using Taco.Gameplay;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
internal static class WhiteFogActualTagReadback {
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const string Dir = @"C:\Users\bestzeng\AppData\Local\Temp\whitefog-actual-tags-6fe47cba5c0a49a1b7b0d4f02dc3a0be";
    static SkillWorkbench window;
    static double start, next;
    static int shot;
    static readonly string result = Path.Combine(Dir,"observations.txt");
    static string chosen;
    static bool waiting;
    static WhiteFogActualTagReadback() {
        if (!File.Exists(Path.Combine(Dir,"requested")) || AssetDatabase.IsAssetImportWorkerProcess()) return;
        EditorApplication.delayCall += Begin;
    }
    static void Write(string text) { File.AppendAllText(result, text + Environment.NewLine); }
    static void Begin() {
        if (Application.isBatchMode) return;
        try {
            var actual = AssetDatabase.LoadAssetAtPath<GameplayTagData>(GameplayTagEditor.AssetPath);
            var shared = GameplayTagData.Shared;
            string path = AssetDatabase.GetAssetPath(shared);
            Write(Application.dataPath + " pid="+System.Diagnostics.Process.GetCurrentProcess().Id+" asset="+path+" same="+(actual && actual==shared)+" dark="+EditorGUIUtility.isProSkin);
            if (!actual || actual!=shared || path!=GameplayTagEditor.AssetPath) return;
            var script=MonoScript.FromScriptableObject(shared);
            Write("Asset GUID="+AssetDatabase.AssetPathToGUID(path)+" mainType="+AssetDatabase.GetMainAssetTypeAtPath(path)+" script="+AssetDatabase.GetAssetPath(script)+" class="+script.GetClass());
            Write("Tags "+string.Join(", ",shared.Definitions.Select(t=>t.Name)));
            window=ScriptableObject.CreateInstance<SkillWorkbench>();window.titleContent=new GUIContent("技能工作台");window.position=new Rect(160,110,1120,475);window.ShowUtility();
            Write("Second view in same project for verification");
            start=EditorApplication.timeSinceStartup; Select("Attack");EditorApplication.update+=Tick;
        } catch(Exception e){Write(e.ToString());}
    }
    static void Select(string name) {
        chosen=name;
        typeof(SkillWorkbench).GetField("page",Flags).SetValue(window,SoftKitty.SkillWorkbench.TagPage);
        typeof(SkillWorkbench).GetMethod("SelectTag",Flags).Invoke(window,new object[]{GameplayTagData.Shared.Definitions.Single(x=>x.Name==name)});
        window.Repaint();shot=0;waiting=true;next=EditorApplication.timeSinceStartup+1;
    }
    static void Tick() {try{
        if (!window || EditorApplication.timeSinceStartup-start>600 || !File.Exists(Path.Combine(Dir,"requested"))) {EditorApplication.update-=Tick;return;}
        if(EditorApplication.timeSinceStartup<next)return;
        next=EditorApplication.timeSinceStartup+.55;
        if(shot++==0){window.Repaint();return;}
        if(waiting) {
            if(shot==2){Capture("before-"+chosen);Write("view "+chosen+" logical="+window.position.size+" scale="+EditorGUIUtility.pixelsPerPoint);}
            var clickFile=Path.Combine(Dir,chosen+".click");
            if(shot<3)return;
            var point=new Vector2(820,187);
            window.SendEvent(new Event {type=EventType.MouseDown, button=0, mousePosition=point});
            window.SendEvent(new Event {type=EventType.MouseUp, button=0, mousePosition=point});
            window.Repaint();waiting=false;shot=0;return;
        }
        var refs=typeof(SkillWorkbench).GetField("tagReferences",Flags).GetValue(window) as string[];
        if(refs==null){
            refs=(string[])typeof(SkillWorkbench).GetMethod("FindTagReferences",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,new object[]{GameplayTagData.Shared,chosen});
            typeof(SkillWorkbench).GetField("tagReferences",Flags).SetValue(window,refs);window.Repaint();shot=0;
            Write(chosen+" ran workbench query directly");return;
        }
        Write(chosen+" actual workbench reference count="+refs.Length+" paths="+string.Join(",",refs));
        Capture(chosen);
        if(chosen=="Attack"){Select("Hit");return;}
        Write("VERIFIED");EditorApplication.update-=Tick;window.Close();
    }catch(Exception e){Write(e.ToString());EditorApplication.update-=Tick;}}
    static void Capture(string name) {
        var par=typeof(EditorWindow).GetField("m_Parent",Flags).GetValue(window);
        var grab=par.GetType().GetMethod("GrabPixels",Flags);
        var rt=RenderTexture.GetTemporary(Mathf.RoundToInt(window.position.width*EditorGUIUtility.pixelsPerPoint),Mathf.RoundToInt(window.position.height*EditorGUIUtility.pixelsPerPoint),0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
        var prev=RenderTexture.active; Texture2D img=null;
        try{
            rt.Create(); grab.Invoke(par,new object[]{rt,new Rect(0,0,rt.width,rt.height)});
            RenderTexture.active=rt;img=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            img.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);img.Apply();
            var pix=img.GetPixels32();var up=new Color32[pix.Length];for(int y=0;y<rt.height;y++)Array.Copy(pix,y*rt.width,up,(rt.height-1-y)*rt.width,rt.width);
            img.SetPixels32(up);img.Apply();File.WriteAllBytes(Path.Combine(Dir,name+".png"),img.EncodeToPNG());
        } finally {RenderTexture.active=prev;RenderTexture.ReleaseTemporary(rt);if(img)UnityEngine.Object.DestroyImmediate(img);}
    }
}