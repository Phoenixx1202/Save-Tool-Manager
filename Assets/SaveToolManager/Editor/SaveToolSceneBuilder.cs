using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace SaveToolManager.Editor
{
    public static class SaveToolSceneBuilder
    {
        [MenuItem("Save Tool Manager/Create Preview Canvas")]
        public static void Create()
        {
            if(!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            ConfigureNavigationAxes();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            ConfigureIconImports();
            const string loadingPath="Assets/Images/App/Loading.png";
            var loadingImporter=(TextureImporter)AssetImporter.GetAtPath(loadingPath);
            loadingImporter.textureType=TextureImporterType.Default;
            loadingImporter.alphaSource=TextureImporterAlphaSource.FromInput;loadingImporter.alphaIsTransparency=true;
            loadingImporter.textureCompression=TextureImporterCompression.Uncompressed;
            loadingImporter.mipmapEnabled=true;loadingImporter.filterMode=FilterMode.Trilinear;
            loadingImporter.wrapMode=TextureWrapMode.Clamp;loadingImporter.maxTextureSize=4096;
            loadingImporter.npotScale=TextureImporterNPOTScale.None;loadingImporter.SaveAndReimport();
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var canvasObject=new GameObject("Save Tool Manager Canvas",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            var canvas=canvasObject.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.additionalShaderChannels=AdditionalCanvasShaderChannels.TexCoord1|AdditionalCanvasShaderChannels.TexCoord2;
            var scaler=canvasObject.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1920,1080);scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.Expand;
            new GameObject("EventSystem",typeof(EventSystem),typeof(StandaloneInputModule));
            var cameraObject=new GameObject("Main Camera",typeof(Camera),typeof(AudioListener));cameraObject.tag="MainCamera";
            var camera=cameraObject.GetComponent<Camera>();camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=new Color(.03f,.05f,.08f);
            var preview=canvasObject.AddComponent<SaveToolCanvas>();
            const string art="Assets/SaveToolManager/Art/";
            const string materialPath="Assets/SaveToolManager/Art/SmoothRoundedUI.mat";
            var material=AssetDatabase.LoadAssetAtPath<Material>(materialPath);
            if(material==null){material=new Material(Shader.Find("SaveToolManager/Smooth Rounded UI"));AssetDatabase.CreateAsset(material,materialPath);}
            preview.roundedMaterial=material;
            preview.loadingArtwork=AssetDatabase.LoadAssetAtPath<Texture2D>(loadingPath);
            preview.menuBlurShader=AssetDatabase.LoadAssetAtPath<Shader>("Assets/SaveToolManager/Art/MenuBlur.shader");
            preview.uiIcons=System.Array.ConvertAll(Directory.GetFiles("Assets/SaveToolManager/Resources/PreviewIcons","*.png"),path=>AssetDatabase.LoadAssetAtPath<Texture2D>(path));
            preview.avatar=AssetDatabase.LoadAssetAtPath<Texture2D>(art+"user-avatar.png");
            preview.cross=AssetDatabase.LoadAssetAtPath<Texture2D>(art+"ControllerCross.png");
            preview.circle=AssetDatabase.LoadAssetAtPath<Texture2D>(art+"ControllerCircle.png");
            preview.triangle=AssetDatabase.LoadAssetAtPath<Texture2D>(art+"ControllerTriangle.png");
            preview.square=AssetDatabase.LoadAssetAtPath<Texture2D>(art+"ControllerSquare.png");
            preview.font=AssetDatabase.LoadAssetAtPath<Font>(art+"Inter.ttf");preview.catalog=AssetDatabase.LoadAssetAtPath<TextAsset>(art+"games.json");
            var games=JsonUtility.FromJson<PreviewCatalog>(preview.catalog.text).games;
            preview.covers=new Texture2D[games.Length];preview.backgrounds=new Texture2D[games.Length];
            for(int i=0;i<games.Length;i++){
                preview.covers[i]=AssetDatabase.LoadAssetAtPath<Texture2D>(art+games[i].slug+"-cover.png");
                preview.backgrounds[i]=AssetDatabase.LoadAssetAtPath<Texture2D>(art+games[i].slug+"-hero.png");
            }
            var shade=new Texture2D(64,64,TextureFormat.RGBA32,false);
            for(int y=0;y<64;y++)for(int x=0;x<64;x++){
                float bottom=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.3f,.85f,y/63f)),left=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.9f,x/63f));
                float top=.6f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.65f,1,y/63f));
                float darkness=1-(1-bottom)*(1-(.28f+.62f*left))*(1-top);
                shade.SetPixel(x,y,new Color(.025f,.045f,.075f,Mathf.Clamp01(darkness)));
            }
            shade.Apply();File.WriteAllBytes(art+"scenery-shade.png",shade.EncodeToPNG());Object.DestroyImmediate(shade);
            AssetDatabase.ImportAsset(art+"scenery-shade.png",ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(art+"scenery-shade.png");
            importer.alphaSource=TextureImporterAlphaSource.FromInput;importer.alphaIsTransparency=true;importer.textureCompression=TextureImporterCompression.Uncompressed;importer.mipmapEnabled=false;importer.SaveAndReimport();
            preview.shade=AssetDatabase.LoadAssetAtPath<Texture2D>(art+"scenery-shade.png");
            var detailShade=new Texture2D(64,64,TextureFormat.RGBA32,false);
            for(int y=0;y<64;y++)for(int x=0;x<64;x++){
                float u=x/63f,v=y/63f;
                float vertical=v<.28f?Mathf.Lerp(1,.95f,v/.28f):v<.7f?Mathf.Lerp(.95f,.44f,(v-.28f)/.42f):Mathf.Lerp(.44f,.375f,(v-.7f)/.3f);
                float horizontal=u<.42f?Mathf.Lerp(.95f,.72f,u/.42f):Mathf.Lerp(.72f,.21f,(u-.42f)/.58f);
                detailShade.SetPixel(x,y,new Color(.035f,.059f,.094f,1-(1-vertical)*(1-horizontal)));
            }
            detailShade.Apply();File.WriteAllBytes(art+"detail-shade.png",detailShade.EncodeToPNG());Object.DestroyImmediate(detailShade);
            AssetDatabase.ImportAsset(art+"detail-shade.png",ImportAssetOptions.ForceSynchronousImport);
            var detailImporter=(TextureImporter)AssetImporter.GetAtPath(art+"detail-shade.png");detailImporter.alphaSource=TextureImporterAlphaSource.FromInput;detailImporter.alphaIsTransparency=true;detailImporter.textureCompression=TextureImporterCompression.Uncompressed;detailImporter.mipmapEnabled=false;detailImporter.SaveAndReimport();
            preview.detailShade=AssetDatabase.LoadAssetAtPath<Texture2D>(art+"detail-shade.png");
            preview.Build();
            const string scenePath="Assets/Scenes/SaveToolManager.unity";
            EditorSceneManager.SaveScene(scene,scenePath);
            EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene(scenePath,true)};
            PlayerSettings.productName="Save Tool Manager";
            AssetDatabase.SaveAssets();
            Debug.Log("[SaveToolManager] Created 1920x1080 Canvas and saved "+scenePath);
        }
        static void ConfigureIconImports()
        {
            var paths=Directory.GetFiles("Assets/SaveToolManager/Resources/PreviewIcons","*.png");
            foreach(var path in paths){
                var importer=(TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType=TextureImporterType.Default;importer.alphaSource=TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency=true;importer.textureCompression=TextureImporterCompression.Uncompressed;
                importer.mipmapEnabled=true;importer.filterMode=FilterMode.Trilinear;importer.wrapMode=TextureWrapMode.Clamp;importer.maxTextureSize=1024;
                importer.SaveAndReimport();
            }
            foreach(var name in new[]{"Circle","Cross","Square","Triangle"}){
                var importer=(TextureImporter)AssetImporter.GetAtPath("Assets/SaveToolManager/Art/Controller"+name+".png");
                importer.textureCompression=TextureImporterCompression.Uncompressed;importer.alphaIsTransparency=true;
                importer.mipmapEnabled=true;importer.filterMode=FilterMode.Trilinear;importer.SaveAndReimport();
            }
        }
        static void ConfigureNavigationAxes()
        {
            var assets=AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/InputManager.asset");
            var settings=new SerializedObject(assets[0]);var axes=settings.FindProperty("m_Axes");
            string[] names={"PreviewDpadHorizontal","PreviewDpadVertical","STM_L2","STM_R2"};
            for(int n=0;n<names.Length;n++){
                bool found=false;for(int i=0;i<axes.arraySize;i++)if(axes.GetArrayElementAtIndex(i).FindPropertyRelative("m_Name").stringValue==names[n])found=true;
                if(found)continue;
                axes.InsertArrayElementAtIndex(axes.arraySize);var axis=axes.GetArrayElementAtIndex(axes.arraySize-1);
                axis.FindPropertyRelative("m_Name").stringValue=names[n];
                foreach(var field in new[]{"descriptiveName","descriptiveNegativeName","negativeButton","positiveButton","altNegativeButton","altPositiveButton"})axis.FindPropertyRelative(field).stringValue="";
                axis.FindPropertyRelative("gravity").floatValue=0;axis.FindPropertyRelative("dead").floatValue=.2f;axis.FindPropertyRelative("sensitivity").floatValue=1;
                axis.FindPropertyRelative("snap").boolValue=false;axis.FindPropertyRelative("invert").boolValue=false;
                axis.FindPropertyRelative("type").intValue=2;axis.FindPropertyRelative("axis").intValue=n<2?5+n:6+n;axis.FindPropertyRelative("joyNum").intValue=0;
            }
            settings.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
