using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
[InitializeOnLoad]
public static class SaveGameplayHudProbe {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
 static SaveGameplayHudProbe(){EditorApplication.update+=Tick;}
 static void Tick(){
  if(!File.Exists("Temp/save-gameplay-ui.request")||EditorApplication.isCompiling||EditorApplication.isUpdating||EditorApplication.isPlayingOrWillChangePlaymode) return;
  if(File.GetLastWriteTimeUtc("Library/ScriptAssemblies/Assembly-CSharp.dll")<File.GetLastWriteTimeUtc("Assets/Code/LoopHud.cs"))return;
  File.Delete("Temp/save-gameplay-ui.request");
  try { GameplayHudSceneBuilder.Build(); Check(); } catch(Exception ex){File.WriteAllText("Temp/save-gameplay-ui.txt","FAIL: "+ex);}
 }
 static T Get<T>(object target,string name)=>(T)target.GetType().GetField(name,Flags).GetValue(target);
 static void Call(object target,string name)=>target.GetType().GetMethod(name,Flags).Invoke(target,null);
 static void Require(bool condition,string message){if(!condition)throw new Exception(message);}
 static void Check(){
  var preview=EditorSceneManager.OpenPreviewScene("Assets/Scenes/SwitchShark.unity");
  RenderTexture rt=null; Texture2D output=null;
  try {
   var hud=preview.GetRootGameObjects().SelectMany(g=>g.GetComponentsInChildren<LoopHud>(true)).Single();
   var canvas=Get<GameObject>(hud,"root");
   Require(canvas!=null,"Saved HUD root missing");
   int count=canvas.transform.childCount;
   Call(hud,"Start"); Call(hud,"Build");
   Require(canvas.transform.childCount==count,"Duplicate widgets created at startup");
   var manager=hud.GetComponent<GameManager>();
   typeof(GameManager).GetProperty("CurrentState",Flags).SetValue(manager,GameState.Day);
   for(int i=0;i<180;i++)Call(hud,"Update");
   foreach(var name in new[]{"statusGroup","clockGroup","radarGroup","bannerGroup","navigationGroup"})
    Require(Get<CanvasGroup>(hud,name).alpha>0.99f,"Invisible "+name);
   foreach(var name in new[]{"circleSprite","ringSprite","arrowSprite"})Require(AssetDatabase.Contains(Get<Sprite>(hud,name)),"Unsaved sprite "+name);
   foreach(var img in canvas.GetComponentsInChildren<Image>(true)) if(img.sprite!=null) Require(AssetDatabase.Contains(img.sprite),"Transient image sprite: "+img.name);
   var root=canvas.GetComponent<Canvas>();
   var go=new GameObject("Gameplay UI preview camera",typeof(Camera));
   UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go,preview);
   var camera=go.GetComponent<Camera>(); camera.scene=preview; camera.orthographic=true;camera.enabled=false;
   camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(0.025f,0.09f,0.14f);
   rt=new RenderTexture(1920,1080,24);rt.Create();camera.targetTexture=rt;
   root.renderMode=RenderMode.ScreenSpaceCamera;root.worldCamera=camera;root.planeDistance=5f;
   foreach(var t in canvas.GetComponentsInChildren<TMPro.TMP_Text>())t.ForceMeshUpdate();Canvas.ForceUpdateCanvases();
   RenderPipeline.SubmitRenderRequest(camera,new UniversalRenderPipeline.SingleCameraRequest{destination=rt});
   var previous=RenderTexture.active;RenderTexture.active=rt;
   output=new Texture2D(1920,1080,TextureFormat.RGB24,false);output.ReadPixels(new Rect(0,0,1920,1080),0,0);output.Apply();RenderTexture.active=previous;
   File.WriteAllBytes("Art/UI/SceneGameplayHud-preview.png",output.EncodeToPNG());
   File.WriteAllText("Temp/save-gameplay-ui.txt","PASS: full HUD saved and reloaded from disk; sprites persisted; Start and repeated Build reuse scene UI without duplicates; shark stats, clock, radar, banner and navigation visible in gameplay. Preview captured.");
  } finally {if(rt!=null){rt.Release();UnityEngine.Object.DestroyImmediate(rt);}if(output!=null)UnityEngine.Object.DestroyImmediate(output);EditorSceneManager.ClosePreviewScene(preview);}
 }
}
