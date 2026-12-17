using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Extensions;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace SPTarkov.Server.Core.DisabledModdedContent.Handlers;

[Injectable]
public sealed class DialogueContentHandler(DisabledModdedItemHelper itemHelper, TradersTable tradersTable)
    : AbstractDisabledModdedContentHandler
{
    public override string HandlerName
    {
        get { return "dialogues"; }
    }

    public override bool CanStore(SptProfile profile, DisabledModdedContentContext context)
    {
        return profile.DialogueRecords?.Any(dialogue =>
                IsFromMissingTrader(dialogue.Value) || dialogue.Value.Messages?.Any(NeedsAttachmentFix) == true
            )
            ?? false;
    }

    public override void Store(SptProfile profile, DisabledModdedContentContext context)
    {
        var stored = context.GetSection<List<DisabledDialogue>>(HandlerName) ?? [];

        foreach (var (dialogueId, dialogue) in profile.DialogueRecords!.Where(dialogue => IsFromMissingTrader(dialogue.Value)).ToList())
        {
            stored.Add(
                new DisabledDialogue
                {
                    StoredAt = context.Timestamp,
                    TraderId = dialogueId,
                    Dialogue = dialogue,
                }
            );
            profile.DialogueRecords!.Remove(dialogueId);
            context.ReportStored(DisabledModdedContentCategory.Mail, dialogueId.ToString());
        }

        foreach (var message in profile.DialogueRecords!.Values.SelectMany(dialogue => dialogue.Messages ?? []))
        {
            FixAttachments(message, context);
        }

        SaveSection(stored, context);
    }

    public override void Restore(SptProfile profile, DisabledModdedContentContext context)
    {
        var stored = context.GetSection<List<DisabledDialogue>>(HandlerName)!;
        profile.DialogueRecords ??= [];

        foreach (var entry in stored.Where(entry => tradersTable.ContainsKey(entry.TraderId)).ToList())
        {
            // Move the message dates forward so nothing expired while the trader was disabled
            var elapsed = context.Timestamp - entry.StoredAt;
            foreach (var message in entry.Dialogue.Messages ?? [])
            {
                message.DateTime += elapsed;
                message.UtcDateTime += elapsed;
                FixAttachments(message, context);
            }

            if (!profile.DialogueRecords.TryAdd(entry.TraderId, entry.Dialogue))
            {
                profile.DialogueRecords[entry.TraderId].Messages?.AddRange(entry.Dialogue.Messages ?? []);
            }

            stored.Remove(entry);
            context.ReportRestored(DisabledModdedContentCategory.Mail, entry.TraderId.ToString());
        }

        SaveSection(stored, context);
    }

    public override void Purge(SptProfile profile, DisabledModdedContentContext context)
    {
        var stored = context.GetSection<List<DisabledDialogue>>(HandlerName) ?? [];
        foreach (var entry in stored)
        {
            // Stored mail is frozen in time, so expiry is judged at the moment it was stored
            foreach (var message in entry.Dialogue.Messages?.Where(message => IsClaimable(message, entry.StoredAt)) ?? [])
            {
                context.StoredItems.AddRange(DisabledItemAssemblyExtensions.SplitIntoRescuedAssemblies(message.Items?.Data));
            }
        }

        context.RemoveSection(HandlerName);
    }

    private static bool IsClaimable(Message message, long timestamp)
    {
        return message.RewardCollected != true && !message.HasExpired(timestamp);
    }

    // The system sender and chat bots are not traders either, so only trader dialogues count
    private bool IsFromMissingTrader(Dialogue dialogue)
    {
        return dialogue.Type == MessageType.NpcTraderMessage && !tradersTable.ContainsKey(dialogue.Id);
    }

    private bool NeedsAttachmentFix(Message message)
    {
        return message.Items?.Data is not null && (itemHelper.HasMissingItem(message.Items.Data) || IsMarkedRewardWithNoItems(message));
    }

    private static bool IsMarkedRewardWithNoItems(Message message)
    {
        return message.Items?.Data?.Count == 0 && message.HasRewards == true;
    }

    private void FixAttachments(Message message, DisabledModdedContentContext context)
    {
        var attachments = message.Items?.Data;
        if (attachments is null)
        {
            return;
        }

        var extraction = itemHelper.ExtractMissingItems(attachments);

        // Collected or expired attachments can no longer be claimed, and storing them would hand them out again
        if (IsClaimable(message, context.Timestamp))
        {
            context.AddStoredItems(extraction.Stored);
        }

        foreach (var rescued in extraction.Rescued)
        {
            rescued.ParentId = message.Items!.Stash?.ToString();
            rescued.SlotId = "main";
            rescued.Location = null;
        }

        if (IsMarkedRewardWithNoItems(message))
        {
            message.HasRewards = false;
            message.RewardCollected = true;
        }
    }

    private void SaveSection(List<DisabledDialogue> stored, DisabledModdedContentContext context)
    {
        SaveOrRemoveSection(context, stored, stored.Count == 0);
    }
}
