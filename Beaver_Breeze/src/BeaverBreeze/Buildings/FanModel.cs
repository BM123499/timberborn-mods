using System;
using Timberborn.BaseComponentSystem;
using Timberborn.BlockSystem;
using Timberborn.Buildings;
using UnityEngine;

namespace BeaverBreeze.Buildings {
  /// <summary>
  /// Cuts the fan's two copies of the vanilla windmill model into the fan's look:
  /// <list type="bullet">
  /// <item>Base (scale 1): only the windmill's box, a full tile, so shafts plug in like on a windmill.</item>
  /// <item>Head (scale 0.4): the tower legs, platform and head without the tail vane, with tinted blades.</item>
  /// </list>
  /// The box, legs and platform are one mesh, and the tail is part of the head's mesh, so the meshes are cut
  /// into their connected pieces and rebuilt without the unwanted ones (ModelCutter).
  /// Positions are judged in each copy's own space, which is the windmill model's space.
  /// </summary>
  internal class FanModel : BaseComponent, IAwakableComponent, IInitializablePreview, IFinishedStateListener {

    public const string BaseName = "Base";
    public const string HeadName = "Head";
    private const string StaticName = "Windmill.Folktails";
    private const string TowerName = "#SmallBaseMIsc";
    private const string RotorName = "#SmallRotorMIsc";
    private const float BoxTop = 1.01f;    // the box ends at height 1.0; the legs start at 0.96, inside it
    private const float TailStart = 2.03f; // the turntable ends at z 2.06; the tail pieces lie behind z 2.03

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly Color BladeTint = new(1f, 0.38f, 0.3f);

    private bool _cut;
    private bool _tinted;

    public void Awake() {
      Cut();
    }

    public void InitializePreview() {
      Cut();
      Tint();
    }

    public void OnEnterFinishedState() {
      Cut();
      Tint();
    }

    public void OnExitFinishedState() {
    }

    /// <summary>The Head copy of the windmill model, where the moving parts live (Base holds a hidden copy).</summary>
    public Transform Head => FindCopy(HeadName);

    private void Cut() {
      if (_cut) {
        return;
      }
      _cut = true;
      var baseCopy = FindCopy(BaseName);
      var head = FindCopy(HeadName);
      if (baseCopy == null || head == null) {
        Debug.LogWarning("[BeaverBreeze] Fan model: Base or Head copy not found");
        return;
      }
      CutChild(baseCopy, StaticName, "box", b => b[4] <= BoxTop);
      var baseTower = FindChild(baseCopy, TowerName);
      if (baseTower != null) {
        baseTower.gameObject.SetActive(false);
      }
      CutChild(head, StaticName, "tower", b => b[4] > BoxTop);
      CutChild(head, TowerName, "no tail", b => b[2] < TailStart);
    }

    /// <summary>
    /// Blades in their own colour. Runs after every component's Awake, so the renderers already hold this
    /// fan's own material instances (EntityMaterials makes them), and the game's highlight still reaches them.
    /// </summary>
    private void Tint() {
      if (_tinted) {
        return;
      }
      _tinted = true;
      var rotor = Head != null ? FindChild(Head, RotorName) : null;
      if (rotor == null) {
        return;
      }
      foreach (var renderer in rotor.GetComponentsInChildren<MeshRenderer>(true)) {
        foreach (var material in renderer.materials) {
          if (material.HasProperty(BaseColorId)) {
            material.SetColor(BaseColorId, material.GetColor(BaseColorId) * BladeTint);
          }
        }
      }
    }

    private Transform FindCopy(string name) => ModelCutter.FindFinishedChild(GameObject, name);

    private static Transform FindChild(Transform root, string name) => ModelCutter.FindChild(root, name);

    private static void CutChild(Transform copy, string childName, string cutName, Func<float[], bool> keepPiece) {
      ModelCutter.CutChild(copy, childName, cutName, keepPiece);
    }
  }
}
