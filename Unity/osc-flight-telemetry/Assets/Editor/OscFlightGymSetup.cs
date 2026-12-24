using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace OscFlightTelemetry.EditorTools
{
    /// <summary>
    /// ステージを体育館 (Assets/gym/3d_Gym.fbx) にする。
    /// 体育館と発射点の位置関係は GliderFlightSharing_VRExperiment の Experiment.unity
    /// (GliderTrajectory_Analysis の軌跡を再生するシーン) と同じ。
    ///   - 発射点の真下の床がワールドの原点 (0, 0, 0)、発射方向が +Z
    ///   - 機体 (PlaneBody) は発射高さ 0.7 m に置き、その下に簡易的な発射台 (Launcher) を作る
    /// 元の部屋 (Room / Stairs と、そのベイク用ライト) は削除せず、非アクティブ + EditorOnly にする。
    /// 機体・パネルなどの移動は初回 (Gym が無いとき) だけ行う。再実行では手で直した位置を維持する。
    /// </summary>
    public static class OscFlightGymSetup
    {
        const string MenuPath = "Tools/OSC Flight/Setup Gym Stage In Open Scene";
        const string GymName = "Gym";
        const string GymPath = "Assets/gym/3d_Gym.fbx";
        const string GymMaterialPath = "Assets/gym/gym.mat"; // FBX には色が無いので全部品に割り当てる

        // 発射点を原点としたときの体育館の中心 (床 25.4 x 32.4 m、発射点は手前の端から 4 m)
        static readonly Vector3 GymPosition = new Vector3(0f, 0f, 12.2f);
        static readonly Vector3 LaunchPosition = new Vector3(0f, 0.7f, 0f);

        // 発射台 (見た目だけの箱)。前端が発射点。高さは機体の胴体の下面 (0.615 m) に触れない値
        const string LauncherName = "Launcher";
        const string LauncherMaterialPath = "Assets/Materials/LauncherGrey.mat";
        static readonly Vector3 LauncherSize = new Vector3(0.75f, 0.61f, 1.4f);

        static readonly string[] OldStage = { "Room", "Stairs", "Point Light", "Light Probe Group", "Reflection Probe" };

        // 手前の壁から離すために +Z へずらすもの
        static readonly string[] ShiftedObjects = { "ControlPanel", "ControlPanelButtons", "OscMonitor", "Cube_OSC_Trigger" };
        const float ShiftZ = 1f;

        [MenuItem(MenuPath)]
        public static void Setup()
        {
            var scene = SceneManager.GetActiveScene();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(GymPath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(GymMaterialPath);
            if (!scene.IsValid() || !scene.isLoaded || model == null || material == null)
            {
                Debug.LogError($"[OscFlight] シーンが開かれていないか、{GymPath} / {GymMaterialPath} がありません。");
                return;
            }
            if (Find(scene, "PlaneBody") == null)
            {
                Debug.LogError("[OscFlight] 'PlaneBody' がシーンに見つかりません。");
                return;
            }

            Undo.SetCurrentGroupName("Setup Gym Stage");
            var undoGroup = Undo.GetCurrentGroup();

            var gym = Find(scene, GymName);
            var firstTime = gym == null;
            if (firstTime)
            {
                gym = (GameObject) PrefabUtility.InstantiatePrefab(model, scene);
                gym.name = GymName;
                gym.transform.position = GymPosition;
                Undo.RegisterCreatedObjectUndo(gym, "Create Gym");
            }
            foreach (var r in gym.GetComponentsInChildren<MeshRenderer>(true))
            {
                Undo.RecordObject(r, "Gym Material");
                r.sharedMaterials = Enumerable.Repeat(material, r.sharedMaterials.Length).ToArray();
                GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic);
                if (r.GetComponent<Collider>() == null) Undo.AddComponent<MeshCollider>(r.gameObject);
            }

            if (Find(scene, LauncherName) == null) CreateLauncher(scene);

            if (firstTime)
            {
                Move(Find(scene, "PlaneBody"), LaunchPosition);
                foreach (var name in ShiftedObjects)
                {
                    var go = Find(scene, name);
                    if (go != null) Move(go, go.transform.position + Vector3.forward * ShiftZ);
                }
                // スポーン地点は発射点の右後ろ (ステージの手前)。向きは発射点と左側のパネルの方。大型スクリーンは飛行経路をふさぐので左の壁へ移す
                var spawn = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<Transform>(true))
                    .FirstOrDefault(t => t.name == "SpawnPoints");
                if (spawn != null)
                {
                    Move(spawn.gameObject, new Vector3(5f, 0f, -1.5f));
                    spawn.rotation = Quaternion.Euler(0f, 120f, 0f); // 子の SpawnPointEntrance は 180 度回っている
                }
                var screen = Find(scene, "StandardMainScreen");
                if (screen != null)
                {
                    Move(screen, new Vector3(-12.2f, 3.4f, 12.2f));
                    screen.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
                }

                foreach (var name in OldStage)
                {
                    var go = Find(scene, name);
                    if (go == null) continue;
                    Undo.RecordObject(go, "Disable Old Stage");
                    go.SetActive(false);
                    go.tag = "EditorOnly";
                }
                SetupLighting(scene);
            }

            Undo.CollapseUndoOperations(undoGroup);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[OscFlight] 体育館ステージを設定しました。シーンを保存してください。");
        }

        static void CreateLauncher(Scene scene)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(LauncherMaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Standard")) { color = new Color(0.35f, 0.37f, 0.40f) };
                AssetDatabase.CreateAsset(material, LauncherMaterialPath);
            }
            var launcher = GameObject.CreatePrimitive(PrimitiveType.Cube);
            launcher.name = LauncherName;
            SceneManager.MoveGameObjectToScene(launcher, scene);
            Object.DestroyImmediate(launcher.GetComponent<Collider>()); // 機体の動きを妨げないように当たり判定は付けない
            launcher.transform.localScale = LauncherSize;
            launcher.transform.position = new Vector3(0f, LauncherSize.y / 2f, -LauncherSize.z / 2f);
            launcher.GetComponent<Renderer>().sharedMaterial = material;
            Undo.RegisterCreatedObjectUndo(launcher, "Create Launcher");
        }

        // 明るさは Experiment.unity と同じ (影なしの平行光 + 一様な環境光)。元の部屋のライトマップは外す
        static void SetupLighting(Scene scene)
        {
            var go = Find(scene, "Directional Light");
            if (go == null)
            {
                go = new GameObject("Directional Light", typeof(Light));
                Undo.RegisterCreatedObjectUndo(go, "Create Light");
            }
            var light = go.GetComponent<Light>();
            Undo.RecordObjects(new Object[] { go, go.transform, light }, "Gym Light");
            go.SetActive(true);
            go.transform.rotation = Quaternion.Euler(55f, -30f, 0f);
            light.type = LightType.Directional;
            light.color = Color.white;
            light.intensity = 1f;
            light.shadows = LightShadows.None;
            light.lightmapBakeType = LightmapBakeType.Realtime;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.62f, 0.62f, 0.62f);
            Lightmapping.lightingDataAsset = null;
        }

        static GameObject Find(Scene scene, string name)
        {
            return scene.GetRootGameObjects().FirstOrDefault(g => g.name == name);
        }

        static void Move(GameObject go, Vector3 position)
        {
            Undo.RecordObject(go.transform, "Move For Gym");
            go.transform.position = position;
        }
    }
}
