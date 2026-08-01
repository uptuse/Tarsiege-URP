using UnityEditor;

namespace Tarsiege.EditorBuild
{
    /// <summary>
    /// Import rules for the fetched rock/cliff meshes under Assets/Meshes/External/.
    /// Nothing governed this folder before, so the two FBXs that landed there earlier
    /// imported with stock settings — including a material import mode that
    /// manufactures broken materials out of textures that were never downloaded.
    ///
    /// The rules live in Apply() rather than in the callback for the same reason they
    /// do in TarsiegeTexturePostprocessor: a postprocessor only ever sees files
    /// imported AFTER it compiled. CliffForge.ReimportPass re-runs Apply over this
    /// folder on every forge and reimports anything that drifted, so the rules hold
    /// no matter what order things landed in.
    /// </summary>
    public class TarsiegeModelPostprocessor : AssetPostprocessor
    {
        internal const string ExternalDir = "Assets/Meshes/External/";

        void OnPreprocessModel()
        {
            Apply((ModelImporter)assetImporter, assetPath);
        }

        /// <summary>
        /// Writes the rules onto an importer. Safe to call on an already-imported
        /// model — the caller reimports if anything actually changed.
        /// Returns false for paths these rules do not govern.
        /// </summary>
        internal static bool Apply(ModelImporter importer, string assetPath)
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.StartsWith(ExternalDir))
                return false;

            // The FBX ships absolute texture paths from PolyHaven's build machine
            // (/home/phadmin/.../textures/rock_face_01_nor_gl_2k.exr) which do not
            // exist here, so ImportViaMaterialDescription silently manufactures broken
            // materials. CliffForge assigns M_Cliff_* explicitly; import none.
            importer.materialImportMode = ModelImporterMaterialImportMode.None;

            // Real-world metres. File scale is authoritative and globalScale must stay
            // 1 — do not "fix" this by scaling the centimetre-unit scans up.
            //
            // The staged scans disagree on declared units: coastal_cliff_02/04,
            // mountainside and coast_rocks_05 carry UnitScaleFactor 100 (metres),
            // while boulder_01, namaqualand_boulder_03, namaqualand_cliff_02 and
            // rock_face_01/02 carry UnitScaleFactor 1 (centimetres). The centimetre
            // group compensates with a x100 localScale on its LOD node transforms,
            // so both groups still land at true world size. That makes raw
            // Mesh.bounds misleading for the second group — rock_face_01's mesh
            // measures 0.07 x 0.06 x 0.05 and only becomes 7.11 x 5.62 x 4.98 once
            // the node scale applies. Anything measuring these prefabs must work in
            // prefab-root space (Renderer.bounds, or mesh bounds times lossyScale),
            // never off Mesh.bounds alone.
            importer.useFileScale = true;
            importer.globalScale = 1f;

            // Static scenery. Animation import on a rock costs import time and adds an
            // Avatar the project will never reference.
            importer.animationType = ModelImporterAnimationType.None;
            importer.importAnimation = false;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importVisibility = false;

            // We author the LOD chain in Tools/blender/decimate_cliffs.py and encode it
            // in the object names (_LOD0.._LOD3), which Unity turns into an LODGroup on
            // its own. Importer-generated mesh LODs would fight that, and they cannot
            // reduce the vertex buffer anyway — only the index buffer.
            importer.generateMeshLods = false;

            // Cliffs are not lightmapped (no ContributeGI), so a UV2 unwrap is pure
            // import cost on meshes this dense.
            importer.generateSecondaryUV = false;

            // PolyHaven bakes its normal maps against MikkTSpace. Recomputing tangents
            // any other way makes every face subtly mis-lit in a way that reads as
            // "the normal map is wrong" rather than as a tangent problem.
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;

            importer.weldVertices = true;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.optimizeMeshPolygons = true;
            importer.optimizeMeshVertices = true;
            importer.indexFormat = ModelImporterIndexFormat.Auto;

            // Collision proxies are authored separately as low-poly assets; keeping the
            // render meshes non-readable halves their memory.
            importer.isReadable = false;
            return true;
        }

        /// <summary>
        /// True when <paramref name="importer"/> already matches the rules — used by
        /// CliffForge to reimport only what actually drifted.
        /// </summary>
        internal static bool Matches(ModelImporter importer, string assetPath,
                                     out string before, out string after)
        {
            before = Describe(importer);
            Apply(importer, assetPath);
            after = Describe(importer);
            return before == after;
        }

        static string Describe(ModelImporter i) =>
            i.materialImportMode + "|" + i.useFileScale + "|" + i.globalScale + "|" +
            i.animationType + "|" + i.generateMeshLods + "|" + i.generateSecondaryUV + "|" +
            i.importNormals + "|" + i.importTangents + "|" + i.weldVertices + "|" +
            i.meshCompression + "|" + i.isReadable + "|" + i.indexFormat;
    }
}
