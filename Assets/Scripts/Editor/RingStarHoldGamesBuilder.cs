using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class RingStarHoldGamesBuilder
{
    public static readonly string[] Actions={"BirdDog","DeadBug"};
    public static readonly string[] Keys={"birddog_star_hold","deadbug_star_hold"};
    public static string Scene(int index)=>"Assets/Scenes/"+Actions[index]+"_RingStar_Hold.unity";
    const string SpriteRoot="Assets/RingStar/Sprites/";
    [MenuItem("Tools/Ring Star/Create BirdDog and DeadBug Hold Games")]
    public static void Build()
    {
        if(EditorApplication.isPlayingOrWillChangePlaymode)throw new InvalidOperationException("Exit Play first.");
        foreach(var path in Enumerable.Range(0,2).Select(Scene))if(File.Exists(path))throw new IOException("Preserving existing scene: "+path);
        foreach(string path in Directory.GetFiles(SpriteRoot,"*.png"))
        {
            var ti=(TextureImporter)AssetImporter.GetAtPath(path.Replace('\\','/'));
            ti.textureType=TextureImporterType.Sprite;ti.textureShape=TextureImporterShape.Texture2D;ti.spriteImportMode=SpriteImportMode.Single;ti.spritePixelsPerUnit=200;
            ti.mipmapEnabled=false;ti.alphaIsTransparency=true;ti.wrapMode=TextureWrapMode.Clamp;ti.filterMode=FilterMode.Bilinear;
            ti.npotScale=TextureImporterNPOTScale.None;ti.textureCompression=TextureImporterCompression.Uncompressed;
            ti.maxTextureSize=4096;var settings=new TextureImporterSettings();ti.ReadTextureSettings(settings);settings.spriteMeshType=SpriteMeshType.FullRect;ti.SetTextureSettings(settings);ti.SaveAndReimport();
        }
        for(int i=0;i<2;i++)
        {
            var source=EditorSceneManager.OpenScene("Assets/Scenes/"+Actions[i]+"_RingSkinC_Recorded.unity");
            var original=source.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<RhythmRingLayout>(true)).Single();
            var originalRhythm=source.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<RhythmModeController>(true)).Single();
            var layoutData=new SerializedObject(original);var pathFields=new Dictionary<string,float>();
            foreach(string field in new[]{"judgementRadius","waistRadius","limbSpawnRadiusMin","limbSpawnRadiusMax","waistSpawnRadiusMin","waistSpawnRadiusMax","sectorEdgePaddingDegrees"})pathFields[field]=layoutData.FindProperty(field).floatValue;
            var rhythmData=new SerializedObject(originalRhythm);
            float entryDuration=rhythmData.FindProperty("noteEntryDurationSeconds").floatValue;
            float entryOffset=rhythmData.FindProperty("targetIndicatorRadius").floatValue+originalRhythm.NoteBaseScale.x*.125f;
            if(!AssetDatabase.CopyAsset(RecordedHoldGamesBuilder.Scene(i),Scene(i)))throw new IOException("Cannot copy hold scene");
            var scene=EditorSceneManager.OpenScene(Scene(i));
            T Find<T>() where T:Component=>scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<T>(true)).Single();
            var entry=Find<GameWorkoutScene>();var game=Find<HipThrustTaikoController>();var shell=Find<HipThrustRingBridgeView>();
            entry.actionId=Keys[i];shell.renderPhaseChart=false;
            // Preserve the calibrated hold-game shell, pause/coach/HUD/result and music.
            // Replace only its three-phase artwork with the supplied star-ring layers.
            foreach(Transform child in shell.artwork.transform)
                if(child.name!="Background"&&child.name!="HUD"&&child.name!="HUD_Sprites")child.gameObject.SetActive(false);
            var background=shell.artwork.transform.Find("Background");
            foreach(Transform child in background)child.gameObject.SetActive(child.name=="rb_bg");
            var sky=background.Find("rb_bg").GetComponent<SpriteRenderer>();sky.sprite=Sprite("rs_bg");
            var material=AssetDatabase.LoadAssetAtPath<Material>("Assets/RingSkinC/SpriteGammaComposite.mat");
            sky.sharedMaterial=material;
            var artwork=new GameObject("Star Ring Hold Artwork");artwork.layer=shell.artwork.layer;artwork.transform.SetParent(shell.artwork.transform,false);
            var presentation=game.gameObject.AddComponent<RingStarHoldPresentation>();presentation.transport=game;presentation.scoring=game.RuleScoring.recordedAction;
            presentation.spriteMaterial=material;presentation.sparkle=Sprite("rs_star_glow");presentation.entrySeconds=entryDuration;presentation.entryOffset=entryOffset;
            var paths=artwork.AddComponent<RhythmRingLayout>();var data=new SerializedObject(paths);
            foreach(var p in pathFields)data.FindProperty(p.Key).floatValue=p.Value;
            data.FindProperty("completeVisualRoot").objectReferenceValue=artwork;data.ApplyModifiedPropertiesWithoutUndo();presentation.paths=paths;
            foreach(var pair in RingStar.StarLayout.Layers)
            {
                string name=pair.Key;
                if(name=="rs_bg"||name=="rs_detail"||name=="rs_shrink"||name.StartsWith("rs_note")||name.StartsWith("rs_burst")||name.StartsWith("rs_perfect"))continue;
                var host=new GameObject(name);host.layer=artwork.layer;host.transform.SetParent(artwork.transform,false);host.transform.localPosition=RingStar.DesignSpace.ToWorld(pair.Value.x,pair.Value.y);
                var sprite=host.AddComponent<SpriteRenderer>();sprite.sprite=Sprite(name);sprite.sharedMaterial=material;sprite.sortingOrder=pair.Value.order;
                if(name.StartsWith("rs_fill"))sprite.color=new Color(1,1,1,.32f);
                if(name.StartsWith("rs_arc"))sprite.color=new Color(1,1,1,.65f);
                if(name.StartsWith("rs_flash")){sprite.color=new Color(1,1,1,0);presentation.flashes[name[name.Length-1]-'A']=sprite;}
                if(name=="rs_spin")presentation.spin=host.transform;
                // Ambient sky only. Never import the demo's timed fake HIT effects.
                if((name.StartsWith("rs_sparkle")||name=="rs_meteor"||name=="rs_lanterns"||name=="rs_star_glow")&&RingStar.StarTimeline.Tracks.TryGetValue(name,out var track))host.AddComponent<RingStar.CssTrack>().Apply(track);
            }
            var notes=new GameObject("Hold Notes");notes.layer=artwork.layer;notes.transform.SetParent(artwork.transform,false);notes.transform.localPosition=RingStar.DesignSpace.RingCenter;presentation.noteRoot=notes.transform;
            string[] labels={"左手","右手","左腿","右腿"};
            for(int lane=0;lane<4;lane++)
            {
                presentation.notes[lane]=Sprite("rs_note_"+(char)('A'+lane));
                var host=new GameObject(labels[lane]);host.layer=artwork.layer;host.transform.SetParent(artwork.transform,false);
                host.transform.localPosition=RingStar.DesignSpace.RingCenter+new Vector3(lane%2==0?-.65f:.65f,lane<2?.65f:-.65f,0);
                var text=host.AddComponent<TextMeshPro>();text.font=entry.font;text.text=labels[lane];text.fontSize=2.3f;text.alignment=TextAlignmentOptions.Center;text.rectTransform.sizeDelta=new Vector2(.75f,.35f);text.GetComponent<MeshRenderer>().sortingOrder=28;
                ColorUtility.TryParseHtmlString(new[]{"#FFC1DC","#FFF0A6","#B8FFF1","#D7CCFF"}[lane],out var color);text.color=color;
            }
            foreach(var label in scene.GetRootGameObjects().SelectMany(r=>r.GetComponentsInChildren<TMP_Text>(true)))
                if(label.name=="Title")label.text=(i==0?"鸟狗式":"死虫式")+" · 星轨保持";
            var card=Find<ActionPreviewCard>();var cardData=new SerializedObject(card);cardData.FindProperty("targetSceneName").stringValue=Path.GetFileNameWithoutExtension(Scene(i));cardData.ApplyModifiedPropertiesWithoutUndo();
            EditorSceneManager.MarkSceneDirty(scene);EditorSceneManager.SaveScene(scene);
            Debug.Log("BUILT_STAR_HOLD "+Scene(i));
        }
        var builds=EditorBuildSettings.scenes.ToList();foreach(string path in Enumerable.Range(0,2).Select(Scene))if(!builds.Any(b=>b.path==path))builds.Add(new EditorBuildSettingsScene(path,true));EditorBuildSettings.scenes=builds.ToArray();AssetDatabase.SaveAssets();
    }
    static Sprite Sprite(string name)
    {
        string path=SpriteRoot+name+".png";
        var sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);
        if(sprite!=null)return sprite;
        AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate|ImportAssetOptions.ForceSynchronousImport);
        sprite=AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault();
        if(sprite==null)throw new IOException("Missing star artwork: "+path+"; imported types="+string.Join(",",AssetDatabase.LoadAllAssetsAtPath(path).Select(a=>a.GetType().Name)));
        return sprite;
    }
}
