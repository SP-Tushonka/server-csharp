using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Utils.Cloners;

namespace SPTarkov.Server.Core.Extensions;

public static class ItemCopyExtensions
{
    /// <summary>
    ///     Copy items and every mutable object they hold.
    ///     A new reference property on <see cref="Upd"/> or its parts must be copied here as well
    /// </summary>
    /// <param name="items">Items to copy</param>
    /// <returns>Copied items</returns>
    public static List<Item> DeepCopy(this List<Item> items)
    {
        var copies = new List<Item>(items.Count);
        foreach (var item in items)
        {
            copies.Add(item.DeepCopy());
        }

        return copies;
    }

    /// <summary>
    ///     Copy an item and every mutable object it holds
    /// </summary>
    /// <param name="item">Item to copy</param>
    /// <returns>Copied item</returns>
    public static Item DeepCopy(this Item item)
    {
        var copy = RecordCopier.Copy(item)!;
        copy.Location = item.Location is ItemLocation location ? RecordCopier.Copy(location) : item.Location;
        copy.Upd = item.Upd?.DeepCopy();

        return copy;
    }

    /// <summary>
    ///     Copy an upd and every mutable object it holds
    /// </summary>
    /// <param name="upd">Upd to copy</param>
    /// <returns>Copied upd</returns>
    public static Upd DeepCopy(this Upd upd)
    {
        var copy = RecordCopier.Copy(upd)!;
        copy.Buff = RecordCopier.Copy(upd.Buff);
        copy.Togglable = RecordCopier.Copy(upd.Togglable);
        copy.Tag = RecordCopier.Copy(upd.Tag);
        copy.FaceShield = RecordCopier.Copy(upd.FaceShield);
        copy.Repairable = RecordCopier.Copy(upd.Repairable);
        copy.RecodableComponent = RecordCopier.Copy(upd.RecodableComponent);
        copy.FireMode = RecordCopier.Copy(upd.FireMode);
        copy.Light = RecordCopier.Copy(upd.Light);
        copy.Key = RecordCopier.Copy(upd.Key);
        copy.Resource = RecordCopier.Copy(upd.Resource);
        copy.MedKit = RecordCopier.Copy(upd.MedKit);
        copy.FoodDrink = RecordCopier.Copy(upd.FoodDrink);
        copy.Dogtag = RecordCopier.Copy(upd.Dogtag);
        copy.Foldable = RecordCopier.Copy(upd.Foldable);
        copy.SideEffect = RecordCopier.Copy(upd.SideEffect);
        copy.RepairKit = RecordCopier.Copy(upd.RepairKit);
        copy.CultistAmulet = RecordCopier.Copy(upd.CultistAmulet);

        copy.Map = RecordCopier.Copy(upd.Map);
        if (copy.Map?.Markers is not null)
        {
            copy.Map.Markers = copy.Map.Markers.Select(marker => RecordCopier.Copy(marker)!).ToList();
        }

        copy.Sight = RecordCopier.Copy(upd.Sight);
        if (copy.Sight is not null)
        {
            copy.Sight.ScopesCurrentCalibPointIndexes = copy.Sight.ScopesCurrentCalibPointIndexes?.ToList();
            copy.Sight.ScopesSelectedModes = copy.Sight.ScopesSelectedModes?.ToList();
        }

        copy.Lockable = RecordCopier.Copy(upd.Lockable);
        if (copy.Lockable is not null)
        {
            copy.Lockable.KeyIds = copy.Lockable.KeyIds?.ToList();
            copy.Lockable.KeyComponent = RecordCopier.Copy(copy.Lockable.KeyComponent);
        }

        return copy;
    }
}
