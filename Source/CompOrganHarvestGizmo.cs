using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace OrganHarvestGizmo;

public class CompProperties_OrganHarvestGizmo : CompProperties
{
    public CompProperties_OrganHarvestGizmo()
    {
        compClass = typeof(CompOrganHarvestGizmo);
    }
}

public class CompOrganHarvestGizmo : ThingComp
{
    public override IEnumerable<Gizmo> CompGetGizmosExtra()
    {
        if (parent is not Pawn pawn || !pawn.IsPrisonerOfColony)
        {
            yield break;
        }

        yield return new Command_OrganHarvest(pawn);
    }
}

public class Command_OrganHarvest : Command_Action
{
    private const string Kidney = "Kidney";
    private const string Lung = "Lung";
    private const string Liver = "Liver";
    private const string Heart = "Heart";
    private const string InstallProstheticHeart = "InstallSimpleProstheticHeart";

    private readonly Pawn pawn;

    public Command_OrganHarvest(Pawn pawn)
    {
        this.pawn = pawn;
        defaultLabel = "Organ harvest";
        defaultDesc = "Left-click queues the full harvest. Right-click for individual procedures.";
        icon = DefDatabase<ThingDef>.GetNamed(Liver).uiIcon;
        iconDrawScale = 1.1f;
        action = QueueFullHarvest;
    }

    public override IEnumerable<FloatMenuOption> RightClickFloatMenuOptions
    {
        get
        {
            yield return new FloatMenuOption("Full harvest", QueueFullHarvest);
            yield return CreateRemovalOption("Harvest kidney", Kidney, preserveOne: true);
            yield return CreateRemovalOption("Harvest lung", Lung, preserveOne: true);
            yield return CreateRemovalOption("Harvest heart", Heart, preserveOne: false);
            yield return CreateProstheticHeartOption();
            yield return CreateRemovalOption("Harvest liver", Liver, preserveOne: false);
            yield return CreateSuspendHarvestOption();
            yield return CreateCancelHarvestOption();
        }
    }

    private FloatMenuOption CreateSuspendHarvestOption()
    {
        List<Bill_Medical> harvestBills = GetHarvestBills();
        if (harvestBills.Count == 0)
        {
            return new FloatMenuOption("Suspend all harvest (no harvest operations queued)", action: null);
        }

        bool suspended = harvestBills.Any(bill => bill.suspended);
        string label = suspended ? "Unsuspend all harvest" : "Suspend all harvest";
        return new FloatMenuOption(label, () =>
        {
            foreach (Bill_Medical bill in harvestBills)
            {
                bill.suspended = !suspended;
            }

            Messages.Message(
                suspended
                    ? $"Unsuspended {harvestBills.Count} organ harvest operation(s) for {pawn.LabelShort}."
                    : $"Suspended {harvestBills.Count} organ harvest operation(s) for {pawn.LabelShort}.",
                MessageTypeDefOf.NeutralEvent,
                historical: false);
        });
    }

    private FloatMenuOption CreateCancelHarvestOption()
    {
        int harvestBillCount = GetHarvestBills().Count;
        if (harvestBillCount == 0)
        {
            return new FloatMenuOption("Cancel all harvest (no harvest operations queued)", action: null);
        }

        return new FloatMenuOption("Cancel all harvest", () =>
        {
            int cancelled = CancelHarvestBills();
            Messages.Message(
                cancelled > 0
                    ? $"Cancelled {cancelled} organ harvest operation(s) for {pawn.LabelShort}."
                    : $"No organ harvest operations were queued for {pawn.LabelShort}.",
                MessageTypeDefOf.NeutralEvent,
                historical: false);
        });
    }

    private List<Bill_Medical> GetHarvestBills()
    {
        if (pawn.BillStack == null)
        {
            return new List<Bill_Medical>();
        }

        return pawn.BillStack.Bills
            .OfType<Bill_Medical>()
            .Where(IsOrganHarvestBill)
            .ToList();
    }

    private bool IsOrganHarvestBill(Bill_Medical bill)
    {
        if (bill.recipe != RecipeDefOf.RemoveBodyPart
            || bill.Part == null
            || bill.deleted)
        {
            return false;
        }

        return bill.Part.def.defName == Kidney
            || bill.Part.def.defName == Lung
            || bill.Part.def.defName == Liver
            || bill.Part.def.defName == Heart;
    }

    private int CancelHarvestBills()
    {
        List<Bill_Medical> harvestBills = GetHarvestBills();
        foreach (Bill_Medical bill in harvestBills)
        {
            pawn.BillStack.Delete(bill);
        }

        return harvestBills.Count;
    }

    private void QueueFullHarvest()
    {
        List<string> queued = new List<string>();
        List<string> skipped = new List<string>();

        QueueRemoval(Kidney, preserveOne: true, queued, skipped);
        QueueRemoval(Lung, preserveOne: true, queued, skipped);
        QueueProstheticHeart(queued, skipped);
        QueueRemoval(Liver, preserveOne: false, queued, skipped);

        ShowQueueSummary(queued, skipped);
    }

    private FloatMenuOption CreateRemovalOption(string label, string partDefName, bool preserveOne)
    {
        if (FindRemovalTarget(partDefName, preserveOne, out string reason) == null)
        {
            return new FloatMenuOption($"{label} ({reason})", action: null);
        }

        return new FloatMenuOption(label, () =>
        {
            List<string> queued = new List<string>();
            List<string> skipped = new List<string>();
            QueueRemoval(partDefName, preserveOne, queued, skipped);
            ShowQueueSummary(queued, skipped);
        });
    }

    private FloatMenuOption CreateProstheticHeartOption()
    {
        if (!TryGetProstheticHeartTarget(out _, out string reason))
        {
            return new FloatMenuOption($"Install prosthetic heart ({reason})", action: null);
        }

        return new FloatMenuOption("Install prosthetic heart", () =>
        {
            List<string> queued = new List<string>();
            List<string> skipped = new List<string>();
            QueueProstheticHeart(queued, skipped);
            ShowQueueSummary(queued, skipped);
        });
    }

    private void QueueRemoval(string partDefName, bool preserveOne, List<string> queued, List<string> skipped)
    {
        BodyPartRecord part = FindRemovalTarget(partDefName, preserveOne, out string reason);
        if (part == null)
        {
            skipped.Add($"{partDefName}: {reason}");
            return;
        }

        RecipeDef recipe = RecipeDefOf.RemoveBodyPart;
        HealthCardUtility.CreateSurgeryBill(pawn, recipe, part, sendMessages: false);
        queued.Add($"{recipe.Worker.GetLabelWhenUsedOn(pawn, part)} ({part.Label})");
    }

    private BodyPartRecord FindRemovalTarget(string partDefName, bool preserveOne, out string reason)
    {
        RecipeDef recipe = RecipeDefOf.RemoveBodyPart;
        List<BodyPartRecord> existingParts = pawn.health.hediffSet.GetNotMissingParts()
            .Where(part => part.def.defName == partDefName)
            .ToList();

        if (preserveOne && existingParts.Count < 2)
        {
            reason = "keeps the last organ";
            return null;
        }

        List<BodyPartRecord> availableParts = recipe.Worker.GetPartsToApplyOn(pawn, recipe)
            .Where(part =>
                part.def.defName == partDefName
                && recipe.AvailableOnNow(pawn, part)
                && HealthUtility.PartRemovalIntent(pawn, part) == BodyPartRemovalIntent.Harvest)
            .ToList();

        BodyPartRecord target = availableParts.FirstOrDefault(IsRightSide) ?? availableParts.FirstOrDefault();
        reason = target == null ? "unavailable" : null;
        return target;
    }

    private void QueueProstheticHeart(List<string> queued, List<string> skipped)
    {
        if (!TryGetProstheticHeartTarget(out BodyPartRecord heart, out string reason))
        {
            skipped.Add($"Prosthetic heart: {reason}");
            return;
        }

        RecipeDef recipe = DefDatabase<RecipeDef>.GetNamed(InstallProstheticHeart);
        HealthCardUtility.CreateSurgeryBill(pawn, recipe, heart, sendMessages: false);
        queued.Add($"{recipe.Worker.GetLabelWhenUsedOn(pawn, heart)} ({heart.Label})");
    }

    private bool TryGetProstheticHeartTarget(out BodyPartRecord heart, out string reason)
    {
        BodyPartRecord existingHeart = pawn.health.hediffSet.GetBodyPartRecord(BodyPartDefOf.Heart);
        heart = existingHeart;
        if (existingHeart == null)
        {
            reason = "heart missing";
            return false;
        }

        if (pawn.health.hediffSet.hediffs.Any(hediff =>
                hediff.Part == existingHeart
                && hediff.def.isBad
                && !hediff.def.countsAsAddedPartOrImplant
                && !(hediff is Hediff_Injury)))
        {
            reason = "heart disease present";
            return false;
        }

        RecipeDef recipe = DefDatabase<RecipeDef>.GetNamed(InstallProstheticHeart);
        heart = recipe.Worker.GetPartsToApplyOn(pawn, recipe)
            .FirstOrDefault(part => part == existingHeart && recipe.AvailableOnNow(pawn, part));
        if (heart == null)
        {
            reason = "heart unavailable";
            return false;
        }

        reason = null;
        return true;
    }

    private static bool IsRightSide(BodyPartRecord part)
    {
        string label = !string.IsNullOrEmpty(part.untranslatedCustomLabel)
            ? part.untranslatedCustomLabel
            : part.customLabel;
        return label != null && label.StartsWith("right ", StringComparison.OrdinalIgnoreCase);
    }

    private void ShowQueueSummary(List<string> queued, List<string> skipped)
    {
        Messages.Message(
            queued.Count > 0
                ? $"Organ harvest for {pawn.LabelShort}. Queued: {string.Join(", ", queued)}."
                : $"Organ harvest for {pawn.LabelShort}. No procedures were queued.",
            MessageTypeDefOf.NeutralEvent,
            historical: false);
    }
}
