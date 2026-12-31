using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace DesertCommandUnity
{
    public sealed class BuildHooks : IPreprocessBuildWithReport
    {
        const string SettingsDir="Assets/Settings";
        const string Mats="Assets/Resources/Materials";
        const string ScenePath="Assets/Scenes/DesertCommand.unity";
        const string Package="Packages/com.unity.render-pipelines.universal";
        public int callbackOrder => -100;
        static bool running;
        [InitializeOnLoadMethod]
        static void FirstImport(){EditorApplication.delayCall+=()=>{if(!EditorApplication.isPlayingOrWillChangePlaymode&&!EditorApplication.isCompiling) Configure();};}
        [MenuItem("Desert Command/Prepare Android Project")]
        public static void PreExport(){Configure();ValidateModels();}
        public void OnPreprocessBuild(BuildReport report){Configure();ValidateModels();}
        static Material GetMaterial(string name,string shaderName){
            string path=Mats+"/"+name+".mat";var m=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(m)return m;
            var shader=Shader.Find(shaderName);if(!shader)throw new BuildFailedException("Unable to find shader "+shaderName);
            m=new Material(shader){name=name};AssetDatabase.CreateAsset(m,path);return m;
        }
        static void SetTransparent(Material m,bool particle=false){
            m.SetFloat("_Surface",1);m.SetFloat("_Blend",0);m.SetFloat("_SrcBlend",(float)BlendMode.SrcAlpha);m.SetFloat("_DstBlend",(float)BlendMode.OneMinusSrcAlpha);m.SetFloat("_ZWrite",0);m.SetOverrideTag("RenderType","Transparent");m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");m.renderQueue=3000;
            if(particle){m.SetFloat("_ColorMode",0);m.SetColor("_BaseColor",Color.white);}
        }
        static void Configure(){
            if(running)return;running=true;
            try{
                Directory.CreateDirectory(SettingsDir);Directory.CreateDirectory(Mats);AssetDatabase.Refresh();
                string rendererPath=SettingsDir+"/DesertRenderer.asset", pipelinePath=SettingsDir+"/DesertURP.asset";
                var renderer=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(rendererPath);
                if(!renderer){renderer=ScriptableObject.CreateInstance<UniversalRendererData>();AssetDatabase.CreateAsset(renderer,rendererPath);ResourceReloader.ReloadAllNullIn(renderer,Package);EditorUtility.SetDirty(renderer);}
                var pipeline=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(pipelinePath);
                bool created=!pipeline;
                if(!pipeline){pipeline=UniversalRenderPipelineAsset.Create(renderer);AssetDatabase.CreateAsset(pipeline,pipelinePath);}
                pipeline.renderScale=1f;pipeline.msaaSampleCount=2;pipeline.shadowDistance=95;pipeline.shadowCascadeCount=2;pipeline.mainLightShadowmapResolution=2048;pipeline.supportsHDR=true;
                var serialized=new SerializedObject(pipeline);var shadow=serialized.FindProperty("m_SoftShadowsSupported");if(shadow!=null)shadow.boolValue=true;serialized.ApplyModifiedPropertiesWithoutUndo();
                GraphicsSettings.defaultRenderPipeline=pipeline;QualitySettings.renderPipeline=pipeline;EditorUtility.SetDirty(pipeline);
                PlayerSettings.companyName="Desert Command";PlayerSettings.productName="Desert Command Unity";PlayerSettings.bundleVersion="0.5.0";
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android,"com.desertcommand.unity");
                PlayerSettings.defaultInterfaceOrientation=UIOrientation.LandscapeLeft;PlayerSettings.colorSpace=ColorSpace.Linear;
                PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel26;PlayerSettings.Android.targetSdkVersion=AndroidSdkVersions.AndroidApiLevelAuto;
                PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android,false);PlayerSettings.SetGraphicsAPIs(BuildTarget.Android,new[]{GraphicsDeviceType.OpenGLES3});
                EditorUserBuildSettings.buildAppBundle=false;
                var ps=AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset");
                if(ps.Length>0){var so=new SerializedObject(ps[0]);var input=so.FindProperty("activeInputHandler");if(input!=null&&input.intValue!=0){input.intValue=0;so.ApplyModifiedPropertiesWithoutUndo();}}
                EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(ScenePath,true)};
                var normalPath="Assets/Resources/Textures/groundNormal.jpg";
                var imp=AssetImporter.GetAtPath(normalPath) as TextureImporter;
                if(imp!=null&&imp.textureType!=TextureImporterType.NormalMap){imp.textureType=TextureImporterType.NormalMap;imp.SaveAndReimport();}
                var ground=GetMaterial("Ground","Universal Render Pipeline/Lit");ground.SetTexture("_BaseMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Textures/ground.jpg"));ground.SetTextureScale("_BaseMap",new Vector2(15,15));ground.SetTexture("_BumpMap",AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));ground.SetTextureScale("_BumpMap",new Vector2(15,15));ground.SetFloat("_BumpScale",.75f);ground.EnableKeyword("_NORMALMAP");ground.SetFloat("_Smoothness",.08f);ground.SetFloat("_Metallic",0);EditorUtility.SetDirty(ground);
                var solid=GetMaterial("Solid","Universal Render Pipeline/Lit");solid.SetFloat("_Smoothness",.24f);solid.SetFloat("_Metallic",.12f);EditorUtility.SetDirty(solid);
                for(int i=0;i<3;i++){var m=GetMaterial("Camo"+i,"Universal Render Pipeline/Lit");m.SetTexture("_DetailAlbedoMap",AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Flags/camo"+i+".png"));m.SetTextureScale("_DetailAlbedoMap",new Vector2(3,3));m.SetFloat("_DetailAlbedoMapScale",.55f);m.EnableKeyword("_DETAIL_SCALED");m.SetFloat("_Smoothness",.28f);EditorUtility.SetDirty(m);}
                var ring=GetMaterial("Ring","Universal Render Pipeline/Unlit");ring.SetColor("_BaseColor",new Color(.88f,.96f,.55f));EditorUtility.SetDirty(ring);
                var particles=GetMaterial("Particles","Universal Render Pipeline/Particles/Unlit");SetTransparent(particles,true);
                var soft=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/Textures/soft.png");
                if(soft)particles.SetTexture("_BaseMap",soft);EditorUtility.SetDirty(particles);
                var ghost=GetMaterial("Ghost","Universal Render Pipeline/Lit");SetTransparent(ghost);EditorUtility.SetDirty(ghost);
                AssetDatabase.SaveAssets();
                // glTFast chooses the material generator based on the active rendering pipeline.
                // Re-import once after pipeline setup, not on every editor startup.
                if(created)foreach(string file in Directory.GetFiles("Assets/Resources/Models","*.glb"))AssetDatabase.ImportAsset(file,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.SaveAssets();
            }finally{running=false;}
        }
        static void ValidateModels(){
            foreach(string key in new[]{"infantry","apc","tank","artillery","rocket","mobileaa","aircraft_0","aircraft_1","aircraft_2","command","barracks","factory","airfield","power","supply","defense","aa","helipad"}){
                var o=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/Models/"+key+".glb");
                if(o==null||o.GetComponentsInChildren<Renderer>(true).Length==0)throw new BuildFailedException("Model failed to import: "+key);
            }
            Debug.Log("Desert Command: asset import verification passed.");
        }
    }
}
