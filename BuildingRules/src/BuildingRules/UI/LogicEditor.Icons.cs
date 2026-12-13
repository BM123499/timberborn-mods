using BuildingRules.Core.Blocks;
using UnityEngine;
using UnityEngine.UIElements;

namespace BuildingRules.UI {

  // What a condition is about, as a picture: in front of its row and beside it in the lists.
  public partial class LogicEditor {
    /// <summary>A row's icon sits in a slot of this size, kept even when empty so the rows' text lines up.</summary>
    private static VisualElement IconSlot(VisualElement icon, float size) {
      var slot = new VisualElement();
      slot.style.width = slot.style.height = size;
      slot.style.flexShrink = 0;
      slot.style.alignItems = Align.Center;
      slot.style.justifyContent = Justify.Center;
      if (icon != null) {
        slot.Add(icon);
      }
      return slot;
    }

    /// <summary>
    /// The icon of a condition. In a list (<paramref name="listed"/>) a condition about a good shows what it reads,
    /// not the good it happens to start with.
    /// </summary>
    private VisualElement ConditionIcon(Condition condition, float size, bool listed = false) {
      switch (condition) {
        case MeasureCondition m:
          if (VariableMeasures.IsVariable(m.Measure)) {
            // As on the actions; its name isn't a good, even when it reads like one.
            return VariableIcon(size);
          }
          if (!listed && BlockText.HasGood(m.Measure) && GoodIcon(m.Good, size) is { } good) {
            return good;
          }
          return GameIcon(MeasureImage(m.Measure), size);
        case SettingCondition s:
          // The same picture as the action that sets it; numbers have none of their own.
          var made = ActionIcon(new RuleAction(s.Setting, s.State), size) ?? GameIcon("ico-automated", size);
          // A list names the setting, not its state now: faded ("haulers off") would read as unavailable.
          if (listed && made is Image image) {
            image.tintColor = Color.white;
          }
          return made;
        case SignalCondition s:
          var source = string.IsNullOrEmpty(s.Name) ? null : _signals.Find(s.Id, s.Name);
          var picture = source ? Icon(source.GetComponent<Timberborn.EntitySystem.LabeledEntity>()?.Image) : null;
          if (picture == null) {
            return GameIcon("ico-automated", size);
          }
          picture.style.width = picture.style.height = size;
          return picture;
        case BuildingStateCondition b:
          return GameIcon(b.State switch {
            BuildingState.MissingInputs => "workplace-goods",
            BuildingState.OutputFull => "storage-goods",
            BuildingState.NoPower => "ico-power",
            _ => "ico-visitors",
          }, size);
        case InputsCondition:
          return GameIcon("workplace-goods", size);
        case SeasonCondition:
          return GameIcon("weather", size);
        case HoursCondition or WorkingHoursCondition:
          return GameIcon("ico-clock", size);
        // No lamps here: the row's own light is beside the icon, and two would seem to disagree.
        case WireCondition:
          return GameIcon("ico-automated", size);
        case ConstantCondition c:
          return GameIcon(c.Value ? "accept-icon" : "ico-gate-closed", size);
        default:
          return null;
      }
    }

    private static string MeasureImage(Measure measure) => WaterMeasures.Base(measure) switch {
      Measure.DistrictStock or Measure.DistrictFillRate or Measure.DistrictCapacity or Measure.DistrictConsumed
          or Measure.DistrictNet or Measure.StockpileStock or Measure.StockpileFill => "storage-goods",
      Measure.DistrictProduced or Measure.ProductionProgress or Measure.FinishedBatches => "workplace-goods",
      Measure.InputStock => "workplace-goods",
      Measure.OutputStock => "storage-goods",
      Measure.ReadyToCollect => "ico-harvesting",
      Measure.SpotsToPlant => "ico-planting",
      Measure.Productivity => "productivity-high",
      Measure.ConstructionProgress => "ico_buildit",
      Measure.BreedingProgress => "ico-child-grow",
      Measure.Workers => "ico-workers",
      Measure.Visitors => "ico-visitors",
      Measure.SupplyHours => "ico-clock",
      Measure.Residents or Measure.DistrictOccupiedBeds => "ico-bed",
      Measure.FreeBedsHere or Measure.DistrictFreeBeds => "ico-bed-empty",
      Measure.DistrictBeds => "ico-houses",
      Measure.DistrictHomeless => "ico-no-bed",
      Measure.DistrictPopulation or Measure.DistrictBeavers or Measure.DistrictWellbeing
          or Measure.DistrictNeed => "ico-beavers",
      Measure.DistrictAdults => "ico-adult",
      Measure.DistrictChildren => "ico-child",
      Measure.DistrictBots => "ico-bot",
      Measure.DistrictContaminated or Measure.DistrictContaminatedAdults or Measure.DistrictContaminatedChildren
          or Measure.DistrictUnhealthyWorkers or Measure.WaterContamination => "ico-contamination",
      Measure.DistrictJobs => "ico-employes",
      Measure.DistrictEmployed or Measure.DistrictHealthyWorkers => "ico-work-beaver",
      Measure.DistrictUnemployed => "ico-no-work-beaver",
      Measure.DistrictVacancies => "ico-work-empty-beaver",
      Measure.WaterDepth or Measure.WaterFlow or Measure.GreatestWaterDepth => "unfiltered-fluid",
      Measure.PowerSupply or Measure.PowerDemand or Measure.PowerMet or Measure.PowerSurplus or Measure.BatteryCharge
          or Measure.BatteryStored or Measure.BatteryCapacity or Measure.OwnPowerOutput => "ico-power",
      Measure.DaysUntilHazard or Measure.DaysUntilTemperate or Measure.HazardDuration => "weather",
      Measure.DayNumber => "calendar",
      Measure.CycleNumber => "calendar-cycle",
      Measure.SciencePoints => "science-icon",
      _ => null,
    };

    /// <summary>One of the game's UI/Images/Game pictures, or null when it has none by that name.</summary>
    private VisualElement GameIcon(string name, float size) {
      var texture = name == null ? null : _skin.Image("UI/Images/Game/" + name);
      if (texture == null) {
        return null;
      }
      var image = new Image { image = texture };
      image.style.width = image.style.height = size;
      return image;
    }
  }

}
