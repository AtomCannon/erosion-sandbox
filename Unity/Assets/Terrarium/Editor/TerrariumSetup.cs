using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Terrarium.EditorTools
{
    /// <summary>Menu item that builds the Terrarium scene from scratch.</summary>
    public static class TerrariumSetup
    {
        public const string ScenePath = "Assets/Terrarium/Terrarium.unity";

        [MenuItem("Terrarium/Create Scene")]
        public static void CreateScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(.066f, .078f, .094f);
            cam.orthographic = true;
            cam.allowMSAA = true;

            var world = new GameObject("Terrarium");
            var sim = world.AddComponent<TerrariumSim>();
            var view = world.AddComponent<TerrariumView>();
            world.AddComponent<PeopleWorld>();
            var ui = world.AddComponent<TerrariumUI>();
            var orbit = camGo.AddComponent<OrbitCamera>();
            orbit.sim = sim;
            view.viewCamera = cam;
            ui.orbit = orbit;

            EditorSceneManager.SaveScene(scene, ScenePath);
            Debug.Log("Terrarium scene created at " + ScenePath + ". Press Play.");
        }
    }
}
