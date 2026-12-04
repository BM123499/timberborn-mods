using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Timberborn.BlockObjectTools;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using Timberborn.TemplateSystem;
using UnityEngine;

namespace BeaverBreeze.Diagnostics {
  /// <summary>
  /// Dev tool: writes the finished model of every building the current faction can place to an OBJ file
  /// (one group per part, named by its path in the model, in grid units: 1 = 1 tile, y up), to see how
  /// vanilla models are split into parts. Models come from placement previews, so nothing has to be built.
  /// Read the files with tools/model_viewer.py.
  /// </summary>
  internal static class ModelDump {

    public const string FolderName = "BeaverBreeze_models";

    /// <summary>Returns the number of buildings written and the folder they are in.</summary>
    public static (int Count, string Folder) DumpBuildings(TemplateService templateService,
                                                           PreviewFactory previewFactory) {
      var folder = Path.Combine(Application.persistentDataPath, FolderName);
      Directory.CreateDirectory(folder);
      var count = 0;
      var log = new StringBuilder("[BeaverBreeze] Building models:\n");
      foreach (var spec in templateService.GetAll<PlaceableBlockObjectSpec>()) {
        var blueprint = spec.Blueprint;
        if (!blueprint.HasSpec<BuildingSpec>() || !blueprint.HasSpec<TemplateSpec>()) {
          continue;
        }
        var template = blueprint.GetSpec<TemplateSpec>().TemplateName;
        GameObject preview = null;
        try {
          preview = previewFactory.Create(spec).GameObject;
          var model = preview.GetComponent<BuildingModel>()?.FinishedModel?.transform
                      ?? FindChild(preview.transform, "#Finished");
          if (model == null) {
            log.Append($"  {template}: no finished model\n");
            continue;
          }
          var size = blueprint.HasSpec<BlockObjectSpec>() ? blueprint.GetSpec<BlockObjectSpec>().Size : Vector3Int.one;
          var obj = new StringBuilder($"# Beaver Breeze model dump: {template}\n# size {size.x} {size.y} {size.z}\n");
          var vertexBase = 1;
          var unreadable = 0;
          Walk(model, model, "", true, obj, ref vertexBase, ref unreadable);
          File.WriteAllText(Path.Combine(folder, Safe(template) + ".obj"), obj.ToString());
          count++;
          log.Append($"  {template}: {vertexBase - 1} vertices"
                     + (unreadable > 0 ? $", {unreadable} unreadable meshes skipped" : "") + "\n");
        } catch (System.Exception e) {
          log.Append($"  {template}: failed ({e.GetType().Name}: {e.Message})\n");
        } finally {
          if (preview != null) {
            Object.Destroy(preview);
          }
        }
      }
      log.Append($"[BeaverBreeze] {count} building models written to {folder}");
      Debug.Log(log.ToString());
      return (count, folder);
    }

    private static Transform FindChild(Transform root, string name) {
      if (string.IsNullOrEmpty(name)) {
        return null;
      }
      foreach (var t in root.GetComponentsInChildren<Transform>(true)) {
        if (t.name == name) {
          return t;
        }
      }
      return null;
    }

    private static void Walk(Transform t, Transform root, string parentPath, bool parentActive, StringBuilder obj,
                             ref int vertexBase, ref int unreadable) {
      var active = parentActive && (t == root || t.gameObject.activeSelf);
      var path = t == root ? "" : parentPath.Length == 0 ? Safe(t.name) : parentPath + "/" + Safe(t.name);
      var mesh = t.GetComponent<MeshFilter>()?.sharedMesh ?? t.GetComponent<SkinnedMeshRenderer>()?.sharedMesh;
      if (mesh != null && !mesh.isReadable) {
        unreadable++;
      } else if (mesh != null) {
        var group = path.Length == 0 ? "(root)" : path;
        if (!active) {
          obj.Append("# inactive ").Append(group).Append('\n');
        }
        obj.Append("g ").Append(group).Append('\n');
        foreach (var v in mesh.vertices) {
          obj.Append("v ").Append(F(root.InverseTransformPoint(t.TransformPoint(v)))).Append('\n');
        }
        var triangles = mesh.triangles;
        for (var i = 0; i + 2 < triangles.Length; i += 3) {
          obj.Append($"f {triangles[i] + vertexBase} {triangles[i + 1] + vertexBase} {triangles[i + 2] + vertexBase}\n");
        }
        vertexBase += mesh.vertexCount;
      }
      for (var i = 0; i < t.childCount; i++) {
        Walk(t.GetChild(i), root, path, active, obj, ref vertexBase, ref unreadable);
      }
    }

    private static string Safe(string name) => name.Replace(' ', '_').Replace('/', '_');

    private static string F(Vector3 v) =>
        string.Join(" ", v.x.ToString("0.####", CultureInfo.InvariantCulture),
                    v.y.ToString("0.####", CultureInfo.InvariantCulture),
                    v.z.ToString("0.####", CultureInfo.InvariantCulture));
  }
}
