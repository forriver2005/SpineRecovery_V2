using System;
using UnityEngine;

/// <summary>Transfers the 18879 browser's SMPL skin matrices to the imported VRM skeleton.</summary>
internal sealed class SmplVrmSkinTransfer
{
    [Serializable]
    private sealed class SkinContract
    {
        public int[] sourceBySkinIndex, vrmSampleIndices;
        public string[] boneNames;
        public float[] joints, alignment, vrmSamplePositions;
        public float scale;
        public MaleSkinBasis male;
    }

    [Serializable]
    private sealed class MaleSkinBasis
    {
        public float[] samplePositions, referenceOffset;
        public float referenceScale;
    }

    // The prediction stream contains SMPL local rotations, in parent-before-child order.
    private static readonly int[] Parents =
    {
        -1, 0, 0, 0, 1, 2, 3, 4, 5, 6, 7, 8,
        9, 9, 9, 12, 13, 14, 16, 17, 18, 19, 20, 21
    };

    private readonly Transform root;
    private readonly SkinnedMeshRenderer renderer;
    private readonly Transform[] skinBones;
    private readonly SkinContract contract;
    private readonly int contractBoneOffset;
    private readonly int[] hierarchyOrder;
    private readonly Matrix4x4[] restMeshBones;
    private readonly Quaternion[] restLocalRotations;
    private readonly Vector3[] restLocalPositions;
    private readonly Vector3[] restLocalScales;
    private readonly Matrix4x4 toSmpl, fromSmpl;
    private readonly Quaternion[] globalRotations = new Quaternion[24];
    private readonly Vector3[] jointPositions = new Vector3[24];
    private Vector3 appliedTranslation;
    internal SkinnedMeshRenderer Skin => renderer;

    // Include the floor offset in the translation removed on the next pose or session release.
    internal void ShiftRoot(Vector3 worldDelta)
    {
        var delta = root.parent != null ? root.parent.InverseTransformVector(worldDelta) : worldDelta;
        root.localPosition += delta;
        appliedTranslation += delta;
    }

    private SmplVrmSkinTransfer(Transform translationRoot, SkinnedMeshRenderer skin,
        SkinContract source, int boneOffset)
    {
        root = translationRoot;
        renderer = skin;
        contract = source;
        contractBoneOffset = boneOffset;
        skinBones = skin.bones;
        hierarchyOrder = new int[skinBones.Length];
        restMeshBones = new Matrix4x4[skinBones.Length];
        restLocalRotations = new Quaternion[skinBones.Length];
        restLocalPositions = new Vector3[skinBones.Length];
        restLocalScales = new Vector3[skinBones.Length];
        // WHY: Unity bakes the VRM's 0.3 scale, X reflection and Z offset into
        // its imported mesh. Fit that affine transform from corresponding vertices.
        bool male = boneOffset != 0;
        Matrix4x4 nativeToUnity = ImportedBasis(skin.sharedMesh, source.vrmSampleIndices,
            male ? source.male.samplePositions : source.vrmSamplePositions);
        Matrix4x4 referenceToSmpl = Matrix4x4.TRS(new Vector3(source.alignment[0],
            source.alignment[1], source.alignment[2]), Quaternion.identity,
            new Vector3(-source.scale, source.scale, source.scale));
        // The male avatar has its own proportions. Align its native bind joints to mesh_edit1
        // before applying the same SMPL skin matrices.
        Matrix4x4 nativeToReference = male ? Matrix4x4.TRS(new Vector3(source.male.referenceOffset[0],
            source.male.referenceOffset[1], source.male.referenceOffset[2]), Quaternion.identity,
            Vector3.one * source.male.referenceScale) : Matrix4x4.identity;
        toSmpl = referenceToSmpl * nativeToReference * nativeToUnity.inverse;
        if (toSmpl.determinant <= 0f)
            throw new InvalidOperationException("The imported VRM skin has an unsupported reflected skeleton basis.");
        fromSmpl = toSmpl.inverse;
        Matrix4x4 inverseMesh = renderer.transform.worldToLocalMatrix;
        for (int i = 0; i < skinBones.Length; i++)
        {
            Transform bone = skinBones[i];
            hierarchyOrder[i] = i;
            restMeshBones[i] = inverseMesh * bone.localToWorldMatrix;
            restLocalRotations[i] = bone.localRotation;
            restLocalPositions[i] = bone.localPosition;
            restLocalScales[i] = bone.localScale;
        }
        Array.Sort(hierarchyOrder, (left, right) => Depth(skinBones[left]).CompareTo(Depth(skinBones[right])));
    }

    /// <summary>Find the primary female or male SKEL skin used by the patient.</summary>
    public static SmplVrmSkinTransfer Create(Animator target, Transform translationRoot = null)
    {
        if (target == null) throw new ArgumentNullException(nameof(target));
        TextAsset data = Resources.Load<TextAsset>("FiveImuSkinTransfer");
        if (data == null) throw new InvalidOperationException("The browser SMPL skin transfer contract is missing.");
        SkinContract source = JsonUtility.FromJson<SkinContract>(data.text);
        if (source == null || source.joints?.Length != 72 || source.alignment?.Length != 3 ||
            source.sourceBySkinIndex?.Length != 25 || source.boneNames?.Length != 25 ||
            source.vrmSampleIndices?.Length != 3 || source.vrmSamplePositions?.Length != 9 || source.scale <= 0f ||
            source.male?.samplePositions?.Length != 9 || source.male.referenceOffset?.Length != 3 ||
            source.male.referenceScale <= 0f)
            throw new InvalidOperationException("The browser SMPL skin transfer contract is invalid.");
        foreach (var skin in target.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (skin.name != "SKEL_Skin" || skin.sharedMesh == null || skin.sharedMesh.vertexCount != 6890) continue;
            var bones = skin.bones;
            int boneOffset = source.boneNames.Length - bones.Length;
            if (boneOffset < 0 || boneOffset > 1 || skin.sharedMesh.bindposes.Length != bones.Length) continue;
            bool matching = true;
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] == null || bones[i].name != source.boneNames[i + boneOffset]) matching = false;
            if (matching) return new SmplVrmSkinTransfer(translationRoot ?? target.transform, skin, source, boneOffset);
        }
        throw new InvalidOperationException("The imported SKEL patient skin is unavailable or reordered.");
    }

    /// <summary>Fit the importer's native-VRM to local-mesh affine basis.</summary>
    private static Matrix4x4 ImportedBasis(Mesh mesh, int[] samples, float[] native)
    {
        Vector3[] vertices = mesh.vertices;
        Vector3 a = vertices[samples[0]];
        Vector3 b = vertices[samples[1]];
        Vector3 c = vertices[samples[2]];
        Vector3 scale = new Vector3((a.x - c.x) / (native[0] - native[6]),
            (a.y - b.y) / (native[1] - native[4]),
            (b.z - c.z) / (native[5] - native[8]));
        Vector3 offset = a - Vector3.Scale(scale,
            new Vector3(native[0], native[1], native[2]));
        Matrix4x4 basis = Matrix4x4.TRS(offset, Quaternion.identity, scale);
        for (int i = 0; i < 3; i++)
        {
            Vector3 expected = new Vector3(native[i * 3], native[i * 3 + 1], native[i * 3 + 2]);
            if (Vector3.Distance(vertices[samples[i]], basis.MultiplyPoint3x4(expected)) > 0.001f)
                throw new InvalidOperationException("Imported VRM vertex order or local basis differs from the browser mesh.");
        }
        if (Mathf.Abs(scale.x + scale.y) > 0.002f ||
            Mathf.Abs(scale.z - scale.y) > 0.002f || scale.y <= 0f)
            throw new InvalidOperationException($"Unsupported imported VRM mesh scale: {scale}.");
        return basis;
    }

    /// <summary>Apply the browser's 24-joint FK and per-skin-bone matrix transfer.</summary>
    public void Apply(Quaternion[] local, Vector3 rootTranslation, Transform fixedLengthHips = null)
    {
        if (local == null || local.Length != 24) throw new ArgumentException("Expected 24 SMPL local rotations.", nameof(local));
        // WHY: The importer baked the VRM mesh to roughly 0.3 of its native size.
        // The transferred skin matrices use that baked mesh basis, so the root
        // must move in the same basis for planted feet and shoulders to cancel.
        Vector3 viewTranslation = renderer.transform.TransformVector(
            fromSmpl.MultiplyVector(rootTranslation));
        Vector3 localTranslation = root.parent != null
            ? root.parent.InverseTransformVector(viewTranslation) : viewTranslation;
        root.localPosition += localTranslation - appliedTranslation;
        appliedTranslation = localTranslation;

        CalculatePose(local);

        // WHY: humanoidPose() transfers the full source skin matrix, including
        // translations for the VRM's consolidated chest, heel and hand bones.
        Matrix4x4 meshToWorld = renderer.transform.localToWorldMatrix;
        foreach (int i in hierarchyOrder)
        {
            Matrix4x4 target = meshToWorld * BoneMatrix(i);
            var bone = skinBones[i];
            // The P07 scorer measures the avatar's chest relative to its pelvis.
            // Retain the bind offsets below the hips so FK and scoring agree.
            if (fixedLengthHips != null && bone != fixedLengthHips && bone.IsChildOf(fixedLengthHips))
            {
                bone.localPosition = restLocalPositions[i];
                bone.rotation = target.rotation;
            }
            else bone.SetPositionAndRotation(target.GetColumn(3), target.rotation);
        }
    }

    internal void CalculatePose(Quaternion[] local)
    {
        // Identical to smplPose(): the parent rotates each SMPL rest-bone offset.
        for (int i = 0; i < 24; i++)
        {
            int parent = Parents[i];
            // Rounded model quaternions accumulate length error along the chain.
            // Matrix4x4.TRS requires a unit rotation.
            globalRotations[i] = (parent < 0 ? local[i] : globalRotations[parent] * local[i]).normalized;
            jointPositions[i] = parent < 0 ? Vector3.zero : jointPositions[parent] +
                globalRotations[parent] * (RestJoint(i) - RestJoint(parent));
        }
    }

    // Same basis and kinematic chain used by the rendered skin. No second mesh bake per frame.
    internal Vector3 Joint(int index) => jointPositions[index];
    internal Quaternion Global(int index) => globalRotations[index];
    // P07 additionally aligns the visible limb chains after SMPL transfer.
    internal Quaternion BeforeContact(Quaternion[] before)
    {
        for (int i = 0; i < skinBones.Length; i++)
        {
            int j = SourceJoint(i);
            if (j >= 0) before[j] = skinBones[i].rotation;
        }
        return renderer.transform.rotation * fromSmpl.rotation;
    }

    internal void ContactRotations(Quaternion basis, Quaternion[] before, Quaternion[] result)
    {
        Array.Copy(globalRotations, result, result.Length);
        var inverse = Quaternion.Inverse(basis);
        for (int i = 0; i < skinBones.Length; i++)
        {
            int j = SourceJoint(i);
            if (j < 0) continue;
            var delta = skinBones[i].rotation * Quaternion.Inverse(before[j]);
            result[j] = (inverse * delta * basis * globalRotations[j]).normalized;
        }
    }

    internal Quaternion LocalFromGlobal(Quaternion[] globals, int j) =>
        Parents[j] < 0 ? globals[j] : (Quaternion.Inverse(globals[Parents[j]]) * globals[j]).normalized;

    // Invert the exact scale and parent transforms used by Apply and ShiftRoot.
    internal Vector3 DisplayTranslation()
    {
        Vector3 world = root.parent != null ? root.parent.TransformVector(appliedTranslation) : appliedTranslation;
        return toSmpl.MultiplyVector(renderer.transform.InverseTransformVector(world));
    }

    internal Vector3 MeshPointToSmpl(Vector3 point) => toSmpl.MultiplyPoint3x4(point);
    internal int SourceJoint(int skinIndex) => contract.sourceBySkinIndex[skinIndex + contractBoneOffset];

    private Matrix4x4 BoneMatrix(int index)
    {
        int source = contract.sourceBySkinIndex[index + contractBoneOffset];
        Matrix4x4 sourceSkin = source < 0 ? Matrix4x4.identity : Matrix4x4.TRS(
            jointPositions[source] - globalRotations[source] * RestJoint(source),
            globalRotations[source], Vector3.one);
        return fromSmpl * sourceSkin * toSmpl * restMeshBones[index];
    }

    /// <summary>Read a reflected SMPL rest joint from the browser contract.</summary>
    internal Vector3 RestJoint(int index) => new Vector3(contract.joints[3 * index],
        contract.joints[3 * index + 1], contract.joints[3 * index + 2]);

    /// <summary>Restore the imported VRM bind pose when prediction stops.</summary>
    public void RestoreRoot()
    {
        if (root != null) root.localPosition -= appliedTranslation;
        appliedTranslation = Vector3.zero;
        foreach (int i in hierarchyOrder)
        {
            if (skinBones[i] == null) continue;
            skinBones[i].localPosition = restLocalPositions[i];
            skinBones[i].localRotation = restLocalRotations[i];
            skinBones[i].localScale = restLocalScales[i];
        }
    }

    /// <summary>Order parent VRM nodes before descendants when setting world rotations.</summary>
    private static int Depth(Transform bone)
    {
        int depth = 0;
        while (bone != null) { depth++; bone = bone.parent; }
        return depth;
    }
}
