using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>
/// Marrow > Build Human Enemies. Turns the Runner, Brute and Crawler FBX files into playable enemies:
/// import settings, materials, animator controllers, prefabs with ragdolls, EnemyTypeSO assets, and the
/// ObjectPool list in the Gameplay scene.
///
/// Safe to run again: prefabs are rebuilt (after asking), but EnemyTypeSO assets and materials that already
/// exist keep whatever was tuned on them.
/// </summary>
public static class MarrowEnemyBuilder
{
    private const string HumansFolder = "Assets/Resources/Prefabs/Enemies/Humans";
    private const string TypesFolder = "Assets/ScriptableObjects/EnemyTypes";
    private const string GameplayScene = "Assets/Scenes/Gameplay.unity";
    private const string SourceMaterial = "Assets/Resources/Textures/Skeleton/Skeleton.mat";
    private const string SourceDropsPrefab = "Assets/Resources/Prefabs/Enemies/Skeleton Sprinter.prefab";
    private const float SkeletonRagdollMass = 20f;   // what the skeleton ragdolls add up to

    private class Spec
    {
        public string folder;          // folder, prefab and asset name
        public string file;            // FBX name, and the prefix of its textures and materials
        public string[] textures;
        public Vector3 boxSize, boxCenter;
        public float stoppingDistance;
        public float ragdollMass;
        public string stumpBone;       // thigh with no leg under it: gets a short collider and no shin
        public float chaseClipSpeed;   // metres a second the chase clip covers at normal speed
        public float attackSpeed = 1f; // animator speed of the swing
        public System.Action<EnemyTypeSO> stats;
    }

    // attackWindup is the moment a fist lands in the clip and attackCoolDown is the clip's length, so the
    // damage arrives with the hit you see. Change attackSpeed and both have to change with it.
    private static readonly Spec[] Specs =
    {
        new Spec
        {
            folder = "Runner Human", file = "Runner_Human", textures = new[] { "body", "head" },
            boxSize = new Vector3(0.6f, 1.8f, 0.6f), boxCenter = new Vector3(0f, 0.9f, 0.1f),
            stoppingDistance = 1f, ragdollMass = SkeletonRagdollMass, chaseClipSpeed = 8.25f,
            stats = t =>
            {
                t.displayName = "Runner"; t.poolSize = 20; t.maxHealth = 45f; t.damage = 20f;
                t.moveSpeed = 10f; t.acceleration = 24f; t.angularSpeed = 360f;
                t.agentRadius = 0.4f; t.agentHeight = 1.8f;
                t.attackCoolDown = 1.467f; t.attackWindup = 0.42f; t.attackRange = 2.2f; t.attackExitRange = 2.9f;
                t.leadTime = 0.9f; t.maxLeadDistance = 7f; t.interceptRange = 5f;
                t.spawnWeight = 1f; t.firstWave = 1;
            }
        },
        new Spec
        {
            folder = "Crawler", file = "Crawler", textures = new[] { "body", "head" },
            boxSize = new Vector3(0.9f, 0.85f, 1.7f), boxCenter = new Vector3(0f, 0.43f, -0.1f),
            stoppingDistance = 1f, ragdollMass = SkeletonRagdollMass, stumpBone = "RightUpLeg", chaseClipSpeed = 6.03f,
            stats = t =>
            {
                t.displayName = "Crawler"; t.poolSize = 12; t.maxHealth = 35f; t.damage = 18f;
                t.moveSpeed = 6f; t.acceleration = 22f; t.angularSpeed = 400f;
                t.agentRadius = 0.4f; t.agentHeight = 0.9f;
                t.attackCoolDown = 1.467f; t.attackWindup = 0.24f; t.attackRange = 1.9f; t.attackExitRange = 2.5f;
                t.leadTime = 0.9f; t.maxLeadDistance = 7f; t.interceptRange = 5f;
                t.spawnWeight = 0.35f; t.firstWave = 2;
            }
        },
        new Spec
        {
            folder = "Brute", file = "Brute", textures = new[] { "body", "head", "gear" },
            boxSize = new Vector3(1.2f, 2f, 1f), boxCenter = new Vector3(0f, 1f, 0.15f),
            stoppingDistance = 1.5f, ragdollMass = SkeletonRagdollMass * 3f, chaseClipSpeed = 4f, attackSpeed = 0.8333f,
            stats = t =>
            {
                t.displayName = "Brute"; t.poolSize = 6; t.maxHealth = 400f; t.damage = 55f;
                t.moveSpeed = 4f; t.acceleration = 10f; t.angularSpeed = 140f;
                t.agentRadius = 0.65f; t.agentHeight = 2.1f;
                t.attackCoolDown = 2.4f; t.attackWindup = 0.9f; t.attackRange = 3f; t.attackExitRange = 3.8f;
                t.leadTime = 0.15f; t.maxLeadDistance = 2f; t.interceptRange = 4f;
                t.spawnWeight = 0.25f; t.firstWave = 3;
            }
        }
    };

    [MenuItem("Marrow/Build Human Enemies")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogError("Marrow: stop Play mode before building the enemies.");
            return;
        }

        if (!Application.isBatchMode)
        {
            bool rebuilding = Specs.Any(s => File.Exists(PrefabPath(s)));
            if (rebuilding && !EditorUtility.DisplayDialog("Rebuild the human enemies?",
                    "The Runner, Crawler and Brute prefabs will be rebuilt, and changes made by hand on those prefabs are lost. " +
                    "Stats on the enemy type assets are kept.", "Rebuild", "Cancel"))
            {
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }
        }

        var types = new List<EnemyTypeSO>();
        foreach (Spec spec in Specs)
        {
            types.Add(BuildEnemy(spec));
        }
        AssetDatabase.SaveAssets();

        WireScene(types);
        Debug.Log("Marrow: Runner, Crawler and Brute are built and in the Gameplay ObjectPool. Press Play.");
    }

    private static string Folder(Spec s) => $"{HumansFolder}/{s.folder}";
    private static string PrefabPath(Spec s) => $"{Folder(s)}/{s.folder}.prefab";

    private static EnemyTypeSO BuildEnemy(Spec spec)
    {
        string fbx = $"{Folder(spec)}/{spec.file}.fbx";
        Dictionary<string, Material> materials = BuildMaterials(spec);
        ImportModel(fbx, materials);
        AnimatorController controller = BuildController(spec, fbx);
        GameObject prefab = BuildPrefab(spec, fbx, materials, controller);
        return BuildType(spec, prefab);
    }

    // ------------------------------------------------------------------ materials

    private static Dictionary<string, Material> BuildMaterials(Spec spec)
    {
        var result = new Dictionary<string, Material>();
        var skeleton = Load<Material>(SourceMaterial);

        foreach (string part in spec.textures)
        {
            string name = $"{spec.file}_{part}";
            Texture2D texture = ImportTexture($"{Folder(spec)}/{name}.png");
            result[name] = GetOrCreateMaterial(spec, name, () =>
            {
                // Copied from the skeleton so snapping, dithering and point filtering match the enemies already in game.
                var mat = new Material(skeleton);
                mat.SetTexture("_BaseMap", texture);
                mat.SetTexture("_MainTex", texture);
                // The skeleton cuts holes with alpha. These textures have none, so draw them as plain solids.
                mat.SetFloat("_AlphaClip", 0f);
                mat.DisableKeyword("_ALPHATEST_ON");
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.renderQueue = -1;
                return mat;
            });
        }

        string eyes = $"{spec.file}_eyes";
        Texture2D head = Load<Texture2D>($"{Folder(spec)}/{spec.file}_head.png");
        result[eyes] = GetOrCreateMaterial(spec, eyes, () =>
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetTexture("_BaseMap", head);
            mat.SetColor("_BaseColor", new Color(0.45f, 0.45f, 0.45f, 1f));   // unlit at full white would glow like a lamp
            return mat;
        });
        return result;
    }

    private static Material GetOrCreateMaterial(Spec spec, string name, System.Func<Material> create)
    {
        string path = $"{Folder(spec)}/{name}.mat";
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            return existing;
        }

        Material mat = create();
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    private static Texture2D ImportTexture(string path)
    {
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        if (importer == null)
        {
            throw new FileNotFoundException("Marrow: missing enemy texture", path);
        }

        importer.filterMode = FilterMode.Point;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.mipmapEnabled = false;
        importer.SaveAndReimport();
        return Load<Texture2D>(path);
    }

    // ------------------------------------------------------------------ model and clips

    private static void ImportModel(string fbx, Dictionary<string, Material> materials)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(fbx);
        if (importer == null)
        {
            throw new FileNotFoundException("Marrow: missing enemy model", fbx);
        }

        // Generic, not Humanoid: the clips were made for these exact skeletons, and Humanoid would drop the jaw,
        // hair, straps, apron and chain, which are all bones Mixamo doesn't have.
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        importer.importAnimation = true;
        importer.animationCompression = ModelImporterAnimationCompression.Off;
        importer.importCameras = false;
        importer.importLights = false;

        foreach (KeyValuePair<string, Material> pair in materials)
        {
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), pair.Key), pair.Value);
        }
        importer.SaveAndReimport();

        ModelImporterClipAnimation[] clips = importer.defaultClipAnimations;
        foreach (ModelImporterClipAnimation clip in clips)
        {
            clip.name = ShortName(clip.takeName);
            clip.loopTime = clip.name == "idleAnim" || clip.name == "attackAnim" || clip.name == "chargeAnim"
                            || clip.name.StartsWith("chaseAnim");
        }
        importer.clipAnimations = clips;
        importer.SaveAndReimport();
    }

    // Blender can prefix a take with the armature's name ("Brute_Rig|idleAnim").
    private static string ShortName(string take) => take.Substring(take.LastIndexOf('|') + 1);

    private static AnimatorController BuildController(Spec spec, string fbx)
    {
        string path = $"{Folder(spec)}/{spec.folder}.controller";
        AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (controller == null)
        {
            controller = AnimatorController.CreateAnimatorControllerAtPath(path);
        }

        AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>().ToArray();
        EnemyTypeSO type = AssetDatabase.LoadAssetAtPath<EnemyTypeSO>(TypePath(spec));
        if (type == null)
        {
            type = ScriptableObject.CreateInstance<EnemyTypeSO>();
            spec.stats(type);
        }

        AnimatorStateMachine machine = controller.layers[0].stateMachine;
        // EnemyAnimator plays these by exact name.
        AnimatorState idle = SetState(machine, clips, spec, "idleAnim", 1f);
        SetState(machine, clips, spec, "chaseAnim", type.moveSpeed / spec.chaseClipSpeed);   // feet match the ground
        SetState(machine, clips, spec, "attackAnim", spec.attackSpeed);
        machine.defaultState = idle;
        EditorUtility.SetDirty(controller);
        return controller;
    }

    private static AnimatorState SetState(AnimatorStateMachine machine, AnimationClip[] clips, Spec spec, string name, float speed)
    {
        AnimationClip clip = clips.FirstOrDefault(c => c.name == name);
        if (clip == null)
        {
            throw new System.InvalidOperationException($"Marrow: {spec.file}.fbx has no clip called {name}. Found: {string.Join(", ", clips.Select(c => c.name))}");
        }

        AnimatorState state = machine.states.Select(s => s.state).FirstOrDefault(s => s.name == name);
        if (state == null)
        {
            state = machine.AddState(name);
        }
        state.motion = clip;
        state.speed = speed;
        return state;
    }

    // ------------------------------------------------------------------ prefab

    private static GameObject BuildPrefab(Spec spec, string fbx, Dictionary<string, Material> materials, AnimatorController controller)
    {
        var root = (GameObject)PrefabUtility.InstantiatePrefab(Load<GameObject>(fbx));
        try
        {
            root.name = spec.folder;
            root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            var skin = root.GetComponentInChildren<SkinnedMeshRenderer>();
            foreach (Material m in skin.sharedMaterials)
            {
                if (m == null || !materials.ContainsValue(m))
                {
                    Debug.LogError($"Marrow: {spec.folder} has a material that wasn't matched ({(m ? m.name : "none")}).", skin);
                }
            }

            PoseAsBound(skin);
            BuildRagdoll(spec, root.transform);

            int enemyLayer = LayerMask.NameToLayer("Enemy");
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                t.gameObject.layer = enemyLayer;
            }

            Animator animator = GetOrAdd<Animator>(root);
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;   // the NavMeshAgent does the moving
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            var agent = root.AddComponent<NavMeshAgent>();
            agent.stoppingDistance = spec.stoppingDistance;   // must sit inside attackRange or the enemy stops short and never swings

            var body = root.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;

            var box = root.AddComponent<BoxCollider>();
            box.size = spec.boxSize;
            box.center = spec.boxCenter;

            root.AddComponent<EnemyStateMachine>();
            root.AddComponent<EnemyNav>();
            root.AddComponent<EnemyHealth>();
            root.AddComponent<EnemyAnimator>();
            root.AddComponent<EnemyRagdoll>();

            SetFields(root.AddComponent<EnemyAttack>(), so => so.FindProperty("playerLayer").intValue = LayerMask.GetMask("Player"));
            SetFields(root.AddComponent<BillBoard>(), so => so.FindProperty("faceTravelDirection").boolValue = true);
            // The tell swells the whole skeleton. Scaling the mesh object does nothing on a skinned mesh.
            Transform rig = skin.bones[0];
            while (rig.parent != root.transform)
            {
                rig = rig.parent;
            }
            SetFields(root.AddComponent<EnemyTelegraph>(), so => so.FindProperty("scaleRoot").objectReferenceValue = rig);

            // Same drops as the skeletons for now, because those drops are the player's ammunition.
            var drops = root.AddComponent<EnemyDrop>();
            EditorUtility.CopySerialized(Load<GameObject>(SourceDropsPrefab).GetComponent<EnemyDrop>(), drops);

            return PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(spec));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// Puts the skeleton in its T-pose. The FBX files open mid-animation, and a ragdoll measured from that pose
    /// would get crooked colliders and joint limits.
    /// </summary>
    private static void PoseAsBound(SkinnedMeshRenderer skin)
    {
        Transform[] bones = skin.bones;
        Matrix4x4[] bind = skin.sharedMesh.bindposes;
        Matrix4x4 mesh = skin.transform.localToWorldMatrix;

        // Parents first, or moving a parent would drag a child that was already placed.
        foreach (int i in Enumerable.Range(0, bones.Length).OrderBy(i => Depth(bones[i])))
        {
            Matrix4x4 m = mesh * bind[i].inverse;
            bones[i].SetPositionAndRotation(m.GetColumn(3), Quaternion.LookRotation(m.GetColumn(2), m.GetColumn(1)));
        }
    }

    private static int Depth(Transform t)
    {
        int depth = 0;
        while (t.parent != null)
        {
            depth++;
            t = t.parent;
        }
        return depth;
    }

    // ------------------------------------------------------------------ ragdoll

    // Same twelve-part layout as the skeletons' hand-built ragdolls. Character faces +Z in a T-pose here.
    private static void BuildRagdoll(Spec spec, Transform root)
    {
        var bones = new Dictionary<string, Transform>();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            bones[t.name.Substring(t.name.LastIndexOf(':') + 1)] = t;
        }

        Vector3 right = Vector3.right, up = Vector3.up, forward = Vector3.forward;
        float shoulders = Vector3.Distance(bones["LeftArm"].position, bones["RightArm"].position);
        float mass = spec.ragdollMass;

        Rigidbody hips = AddTorso(bones["Hips"], bones["Spine1"].position, shoulders * 0.85f, mass * 0.2f);
        Rigidbody chest = AddTorso(bones["Spine1"], bones["Neck"].position, shoulders, mass * 0.2f);
        AddJoint(chest, hips, right, forward, -20f, 20f, 10f);

        Transform headBone = bones["Head"];
        float headRadius = Vector3.Distance(headBone.position, bones["Neck"].position) * 0.95f;
        var headCollider = headBone.gameObject.AddComponent<SphereCollider>();
        headCollider.center = headBone.InverseTransformPoint(headBone.position + up * headRadius);
        headCollider.radius = headRadius / Scale(headBone);
        AddJoint(AddBody(headBone, mass * 0.06f), chest, right, forward, -40f, 25f, 25f);

        foreach (string side in new[] { "Left", "Right" })
        {
            // Unity counts a joint's twist against the axis, so -110..0 lets the forearm fold forward and no further back.
            Vector3 elbowAxis = side == "Left" ? up : -up;

            Rigidbody arm = AddLimb(bones[side + "Arm"], bones[side + "ForeArm"].position, 0.2f, mass * 0.05f);
            AddJoint(arm, chest, forward, up, -80f, 80f, 50f);
            Rigidbody foreArm = AddLimb(bones[side + "ForeArm"], bones[side + "Hand"].position, 0.2f, mass * 0.05f);
            AddJoint(foreArm, arm, elbowAxis, forward, -110f, 0f, 5f);

            string thighName = side + "UpLeg";
            Transform thigh = bones[thighName];
            Vector3 knee = bones[side + "Leg"].position;
            if (thighName == spec.stumpBone)
            {
                AddJoint(AddLimb(thigh, Vector3.Lerp(thigh.position, knee, 0.6f), 0.25f, mass * 0.06f), hips, right, forward, -20f, 70f, 30f);
                continue;
            }

            Rigidbody upperLeg = AddLimb(thigh, knee, 0.18f, mass * 0.085f);
            AddJoint(upperLeg, hips, right, forward, -20f, 70f, 30f);
            Rigidbody lowerLeg = AddLimb(bones[side + "Leg"], bones[side + "Foot"].position, 0.16f, mass * 0.085f);
            AddJoint(lowerLeg, upperLeg, right, forward, -100f, 0f, 5f);
        }
    }

    private static Rigidbody AddTorso(Transform bone, Vector3 top, float width, float mass)
    {
        Vector3 size = new Vector3(width, Vector3.Distance(bone.position, top), width * 0.6f);
        var box = bone.gameObject.AddComponent<BoxCollider>();
        box.center = bone.InverseTransformPoint((bone.position + top) * 0.5f);
        Vector3 local = bone.InverseTransformVector(Vector3.right * size.x);
        Vector3 localUp = bone.InverseTransformVector(Vector3.up * size.y);
        Vector3 localForward = bone.InverseTransformVector(Vector3.forward * size.z);
        box.size = new Vector3(
            Mathf.Max(Mathf.Abs(local.x), Mathf.Abs(localUp.x), Mathf.Abs(localForward.x)),
            Mathf.Max(Mathf.Abs(local.y), Mathf.Abs(localUp.y), Mathf.Abs(localForward.y)),
            Mathf.Max(Mathf.Abs(local.z), Mathf.Abs(localUp.z), Mathf.Abs(localForward.z)));
        return AddBody(bone, mass);
    }

    private static Rigidbody AddLimb(Transform bone, Vector3 end, float thickness, float mass)
    {
        Vector3 local = bone.InverseTransformPoint(end);
        int axis = 0;
        for (int i = 1; i < 3; i++)
        {
            if (Mathf.Abs(local[i]) > Mathf.Abs(local[axis]))
            {
                axis = i;
            }
        }

        var capsule = bone.gameObject.AddComponent<CapsuleCollider>();
        capsule.direction = axis;
        capsule.height = local.magnitude;
        capsule.radius = local.magnitude * thickness;
        capsule.center = local * 0.5f;
        return AddBody(bone, mass);
    }

    private static Rigidbody AddBody(Transform bone, float mass)
    {
        var body = bone.gameObject.AddComponent<Rigidbody>();
        body.mass = mass;
        return body;
    }

    private static void AddJoint(Rigidbody body, Rigidbody parent, Vector3 twistAxis, Vector3 swingAxis, float low, float high, float swing)
    {
        var joint = body.gameObject.AddComponent<CharacterJoint>();
        joint.connectedBody = parent;
        joint.axis = body.transform.InverseTransformDirection(twistAxis);
        joint.swingAxis = body.transform.InverseTransformDirection(swingAxis);
        joint.lowTwistLimit = new SoftJointLimit { limit = low };
        joint.highTwistLimit = new SoftJointLimit { limit = high };
        joint.swing1Limit = new SoftJointLimit { limit = swing };
        joint.swing2Limit = new SoftJointLimit { limit = swing };
        joint.enableProjection = true;   // stops limbs stretching away from the body on a hard hit
    }

    private static float Scale(Transform t)
    {
        Vector3 s = t.lossyScale;
        return Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
    }

    // ------------------------------------------------------------------ enemy type and scene

    private static string TypePath(Spec spec) => $"{TypesFolder}/{spec.folder}.asset";

    private static EnemyTypeSO BuildType(Spec spec, GameObject prefab)
    {
        var type = AssetDatabase.LoadAssetAtPath<EnemyTypeSO>(TypePath(spec));
        if (type == null)
        {
            type = ScriptableObject.CreateInstance<EnemyTypeSO>();
            spec.stats(type);
            type.overrideAgentSize = true;
            AssetDatabase.CreateAsset(type, TypePath(spec));
        }

        type.prefab = prefab;
        EditorUtility.SetDirty(type);
        return type;
    }

    private static void WireScene(List<EnemyTypeSO> types)
    {
        Scene scene = SceneManager.GetSceneByPath(GameplayScene);
        if (!scene.isLoaded)
        {
            scene = EditorSceneManager.OpenScene(GameplayScene, OpenSceneMode.Single);
        }

        ObjectPool pool = FindInScene<ObjectPool>(scene);
        WaveManager waves = FindInScene<WaveManager>(scene);
        if (pool == null || waves == null)
        {
            Debug.LogError("Marrow: the Gameplay scene has no ObjectPool or no WaveManager, so nothing was wired up.");
            return;
        }

        SetFields(pool, so =>
        {
            // Keep any types already listed, drop the empty slots, add the new ones.
            SerializedProperty list = so.FindProperty("enemyTypes");
            var all = new List<Object>();
            for (int i = 0; i < list.arraySize; i++)
            {
                Object entry = list.GetArrayElementAtIndex(i).objectReferenceValue;
                if (entry != null && !all.Contains(entry))
                {
                    all.Add(entry);
                }
            }
            all.AddRange(types.Where(t => !all.Contains(t)));

            list.arraySize = all.Count;
            for (int i = 0; i < all.Count; i++)
            {
                list.GetArrayElementAtIndex(i).objectReferenceValue = all[i];
            }
        });

        // The scene was saved with a one-enemy-at-a-time test setup. Go back to the WaveManager prefab's numbers.
        var waveFields = new SerializedObject(waves);
        foreach (string field in new[] { "baseEnemies", "maxActiveEnemies" })
        {
            SerializedProperty property = waveFields.FindProperty(field);
            if (property.prefabOverride && property.intValue == 1)
            {
                PrefabUtility.RevertPropertyOverride(property, InteractionMode.AutomatedAction);
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
    }

    // ------------------------------------------------------------------ helpers

    private static T FindInScene<T>(Scene scene) where T : Component
    {
        return scene.GetRootGameObjects().Select(g => g.GetComponentInChildren<T>(true)).FirstOrDefault(c => c != null);
    }

    private static void SetFields(Object target, System.Action<SerializedObject> edit)
    {
        var so = new SerializedObject(target);
        edit(so);
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static T GetOrAdd<T>(GameObject go) where T : Component
    {
        T found = go.GetComponent<T>();
        return found != null ? found : go.AddComponent<T>();
    }

    private static T Load<T>(string path) where T : Object
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null)
        {
            throw new FileNotFoundException($"Marrow: could not load {typeof(T).Name}", path);
        }
        return asset;
    }
}
