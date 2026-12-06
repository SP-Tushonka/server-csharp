using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;

namespace SPTarkov.Server.Core.Models.Spt.Bots;

/// <summary>
///     Loose stacks of spare rounds for a weapon without a detachable magazine
/// </summary>
/// <param name="StackCount">Number of stacks to add</param>
/// <param name="StackSize">Size of each stack as a share of a full stack</param>
/// <param name="Containers">Containers the stacks go into in order</param>
public record LooseAmmoGeneration(int StackCount, MinMax<double> StackSize, HashSet<EquipmentSlots> Containers);
