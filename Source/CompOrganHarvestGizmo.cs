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
    private const string ProstheticHeart = "SimpleProstheticHeart";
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
            yield return new FloatMenuOption("Harvest no liver", QueueHarvestNoLiver);
            yield return CreateRemovalOption("Harvest kidney", Kidney, preserveOne: true);
            yield return CreateRemovalOption("Harvest lung", Lung, preserveOne: true);
            if (!HasInstalledProstheticHeart())
            {
                yield return CreateRemovalOption("Harvest heart", Heart, preserveOne: false);
            }
            yield return CreateProstheticHeartOption();
            yield return CreateRemovalOption("Harvest liver", Liver, preserveOne: false);
            yield return CreateSuspendHarvestOption();
            yield return CreateCancelHarvestOption();
        }
    }

    public void QueueFullHarvest()
    {
        ShowQueueSummary(QueueHarvest(includeLiver: true));
    }

    public void QueueHarvestNoLiver()
    {
        ShowQueueSummary(QueueHarvest(includeLiver: false));
    }

    internal List<string> QueueHarvestWithoutSummary(bool includeLiver)
    {
        return QueueHarvest(includeLiver);
    }

    private List<string> QueueHarvest(bool includeLiver)
    {
        List<string> queued = new List<string>();
        List<string> skipped = new List<string>();

        QueueRemoval(Kidney, preserveOne: true, queued, skipped);
        QueueRemoval(Lung, preserveOne: true, queued, skipped);
        bool prostheticHeartReady = QueueProstheticHeart(queued, skipped);
        if (includeLiver && prostheticHeartReady)
        {
            QueueRemoval(Liver, preserveOne: false, queued, skipped);
        }
        else if (includeLiver)
        {
            skipped.Add("Liver: prosthetic heart installation required");
        }

        return queued;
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
            ShowQueueSummary(queued);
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
            ShowQueueSummary(queued);
        });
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

    private void QueueRemoval(string partDefName, bool preserveOne, List<string> queued, List<string> skipped)
    {
        BodyPartRecord part = FindRemovalTarget(partDefName, preserveOne, out string reason);
        if (part == null)
        {
            skipped.Add($"{partDefName}: {reason}");
            return;
        }

        RecipeDef recipe = RecipeDefOf.RemoveBodyPart;
        if (HasQueuedSurgeryBill(recipe, part))
        {
            skipped.Add($"{partDefName}: already queued");
            return;
        }

        HealthCardUtility.CreateSurgeryBill(pawn, recipe, part, sendMessages: false);
        queued.Add($"{recipe.Worker.GetLabelWhenUsedOn(pawn, part)} ({part.Label})");
    }

    private BodyPartRecord FindRemovalTarget(string partDefName, bool preserveOne, out string reason)
    {
        if (partDefName == Heart && HasInstalledProstheticHeart())
        {
            reason = "prosthetic heart cannot be harvested";
            return null;
        }

        RecipeDef recipe = RecipeDefOf.RemoveBodyPart;
        List<BodyPartRecord> existingParts = pawn.health.hediffSet.GetNotMissingParts()
            .Where(part => part.def.defName == partDefName)
            .ToList();

        HashSet<BodyPartRecord> queuedParts = GetQueuedRemovalParts(partDefName);
        int queuedExistingParts = existingParts.Count(queuedParts.Contains);
        if (preserveOne && existingParts.Count - queuedExistingParts < 2)
        {
            reason = queuedExistingParts > 0 ? "already queued" : "keeps the last organ";
            return null;
        }

        List<BodyPartRecord> availableParts = recipe.Worker.GetPartsToApplyOn(pawn, recipe)
            .Where(part =>
                part.def.defName == partDefName
                && !queuedParts.Contains(part)
                && recipe.AvailableOnNow(pawn, part)
                && HealthUtility.PartRemovalIntent(pawn, part) == BodyPartRemovalIntent.Harvest)
            .ToList();

        BodyPartRecord target = availableParts.FirstOrDefault(IsRightSide) ?? availableParts.FirstOrDefault();
        reason = target == null ? "unavailable" : null;
        return target;
    }

    private bool HasInstalledProstheticHeart()
    {
        BodyPartRecord heart = pawn.health.hediffSet.GetBodyPartRecord(BodyPartDefOf.Heart);
        return heart != null && pawn.health.hediffSet.hediffs.Any(hediff =>
            hediff.Part == heart && hediff.def.defName == ProstheticHeart);
    }

    private bool QueueProstheticHeart(List<string> queued, List<string> skipped)
    {
        if (HasInstalledProstheticHeart())
        {
            return true;
        }

        if (!TryGetProstheticHeartTarget(out BodyPartRecord heart, out string reason))
        {
            skipped.Add($"Prosthetic heart: {reason}");
            return false;
        }

        RecipeDef recipe = DefDatabase<RecipeDef>.GetNamed(InstallProstheticHeart);
        Bill_Medical existingBill = GetQueuedSurgeryBill(recipe, heart);
        if (existingBill != null)
        {
            skipped.Add("Prosthetic heart: already queued");
            return !existingBill.suspended;
        }

        HealthCardUtility.CreateSurgeryBill(pawn, recipe, heart, sendMessages: false);
        queued.Add($"{recipe.Worker.GetLabelWhenUsedOn(pawn, heart)} ({heart.Label})");
        return true;
    }

    private bool HasQueuedSurgeryBill(RecipeDef recipe, BodyPartRecord part)
    {
        return GetQueuedSurgeryBill(recipe, part) != null;
    }

    private Bill_Medical GetQueuedSurgeryBill(RecipeDef recipe, BodyPartRecord part)
    {
        return pawn.BillStack?.Bills
            .OfType<Bill_Medical>()
            .FirstOrDefault(bill => !bill.deleted && bill.recipe == recipe && bill.Part == part);
    }

    private HashSet<BodyPartRecord> GetQueuedRemovalParts(string partDefName)
    {
        if (pawn.BillStack == null)
        {
            return new HashSet<BodyPartRecord>();
        }

        return pawn.BillStack.Bills
            .OfType<Bill_Medical>()
            .Where(bill =>
                !bill.deleted
                && bill.recipe == RecipeDefOf.RemoveBodyPart
                && bill.Part != null
                && bill.Part.def.defName == partDefName)
            .Select(bill => bill.Part)
            .ToHashSet();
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
        return bill.Part != null
            && !bill.deleted
            && ((bill.recipe == RecipeDefOf.RemoveBodyPart
                    && (bill.Part.def.defName == Kidney
                        || bill.Part.def.defName == Lung
                        || bill.Part.def.defName == Liver
                        || bill.Part.def.defName == Heart))
                || (bill.recipe.defName == InstallProstheticHeart
                    && bill.Part.def.defName == Heart));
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

    public int CancelAllHarvest()
    {
        return CancelHarvestBills();
    }

    public int SetSuspendAllHarvest(bool suspended)
    {
        List<Bill_Medical> harvestBills = GetHarvestBills();
        foreach (Bill_Medical bill in harvestBills)
        {
            bill.suspended = suspended;
        }

        return harvestBills.Count;
    }

    private void ShowQueueSummary(List<string> queued)
    {
        if (queued.Count == 0)
        {
            return;
        }

        Messages.Message(
            $"Organ harvest for {pawn.LabelShort}. Queued: {string.Join(", ", queued)}.",
            new LookTargets(pawn),
            MessageTypeDefOf.NeutralEvent,
            historical: false);
    }
}

public class Designator_OrganHarvest : Designator
{
    public Designator_OrganHarvest()
    {
        defaultLabel = "Organ harvest";
        defaultDesc = "Queue organ harvesting bills on colony prisoners.";
        icon = DefDatabase<ThingDef>.GetNamed("Liver").uiIcon;
        iconDrawScale = 1.1f;
        useMouseIcon = true;
        tutorTag = "OrganHarvest";
        hotKey = KeyBindingDefOf.Misc12;
        soundDragSustain = SoundDefOf.Designate_DragStandard;
        soundDragChanged = SoundDefOf.Designate_DragStandard_Changed;
        soundSucceeded = SoundDefOf.Designate_HarvestPlants;
    }

    public override DrawStyleCategoryDef DrawStyleCategory => DrawStyleCategoryDefOf.FilledRectangle;

    public override AcceptanceReport CanDesignateThing(Thing t)
    {
        return t is Pawn pawn && pawn.IsPrisonerOfColony
            ? AcceptanceReport.WasAccepted
            : "Only colony prisoners can be organ harvested.";
    }

    public override AcceptanceReport CanDesignateCell(IntVec3 c)
    {
        if (!c.InBounds(Map) || c.Fogged(Map))
        {
            return false;
        }

        return c.GetThingList(Map).Any(thing => CanDesignateThing(thing).Accepted);
    }

    public override void DesignateThing(Thing t)
    {
        if (t is Pawn pawn)
        {
            new Command_OrganHarvest(pawn).QueueFullHarvest();
        }
    }

    public override void DesignateSingleCell(IntVec3 c)
    {
        foreach (Thing thing in c.GetThingList(Map).ToList())
        {
            if (CanDesignateThing(thing).Accepted)
            {
                DesignateThing(thing);
            }
        }
    }

    public override void SelectedUpdate()
    {
        GenUI.RenderMouseoverBracket();
    }

    public override IEnumerable<FloatMenuOption> RightClickFloatMenuOptions
    {
        get
        {
            yield return new FloatMenuOption("Full harvest all prisoners", () =>
            {
                ApplyHarvestToPrisoners(includeLiver: true);
            });
            yield return new FloatMenuOption("Harvest no liver all prisoners", () =>
            {
                ApplyHarvestToPrisoners(includeLiver: false);
            });
            yield return new FloatMenuOption("Suspend all harvest", () =>
            {
                ApplyToPrisoners(pawn => new Command_OrganHarvest(pawn).SetSuspendAllHarvest(true));
            });
            yield return new FloatMenuOption("Unsuspend all harvest", () =>
            {
                ApplyToPrisoners(pawn => new Command_OrganHarvest(pawn).SetSuspendAllHarvest(false));
            });
            yield return new FloatMenuOption("Cancel all harvest", () =>
            {
                ApplyToPrisoners(pawn => new Command_OrganHarvest(pawn).CancelAllHarvest());
            });
        }
    }

    private void ApplyToPrisoners(Action<Pawn> action)
    {
        foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned
            .Where(pawn => pawn.IsPrisonerOfColony)
            .ToList())
        {
            action(pawn);
        }
    }

    private void ApplyHarvestToPrisoners(bool includeLiver)
    {
        List<(Pawn Pawn, List<string> Operations)> results = new List<(Pawn, List<string>)>();
        foreach (Pawn pawn in Map.mapPawns.AllPawnsSpawned
            .Where(pawn => pawn.IsPrisonerOfColony)
            .ToList())
        {
            List<string> operations = new Command_OrganHarvest(pawn)
                .QueueHarvestWithoutSummary(includeLiver);
            if (operations.Count > 0)
            {
                results.Add((pawn, operations));
            }
        }

        List<List<(Pawn Pawn, List<string> Operations)>> groups =
            new List<List<(Pawn, List<string>)>>();
        foreach ((Pawn Pawn, List<string> Operations) result in results)
        {
            List<(Pawn Pawn, List<string> Operations)> group = groups.FirstOrDefault(entries =>
                entries[0].Operations.SequenceEqual(result.Operations, StringComparer.Ordinal));
            if (group == null)
            {
                group = new List<(Pawn, List<string>)>();
                groups.Add(group);
            }

            group.Add(result);
        }

        foreach (List<(Pawn Pawn, List<string> Operations)> group in groups)
        {
            List<Pawn> pawns = group.Select(entry => entry.Pawn).ToList();
            string pawnNames = pawns.Count == 1
                ? pawns[0].LabelShort
                : $"[{string.Join(", ", pawns.Select(pawn => pawn.LabelShort))}]";
            Messages.Message(
                $"Organ harvest for {pawnNames}. Queued: {string.Join(", ", group[0].Operations)}.",
                new LookTargets(pawns),
                MessageTypeDefOf.NeutralEvent,
                historical: false);
        }
    }
}
