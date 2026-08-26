using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds and refreshes the world-space status display for robots, flies, and observer energy.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SpriteRenderer))]
public class FieldStatusUI : MonoBehaviour
{
    private const int SegmentCount = 10;

    [Header("UI Sprites")]
    [SerializeField] private Sprite barSprite;
    [SerializeField] private Sprite redBarSprite;
    [SerializeField] private Sprite flySprite;
    [SerializeField] private Sprite[] observerDetectedSprites;

    [Header("Observer Status Sprites")]
    [SerializeField] private Sprite cheersSprite;
    [SerializeField] private Sprite shockedSprite;
    [SerializeField] private Sprite observerEnergyBarSprite;
    [SerializeField] private Sprite observerEntryAnnouncementSprite;
    [SerializeField, Min(0.05f)] private float observerEntryBlinkInterval = 0.35f;

    [Header("Worker Status Sprites")]
    [SerializeField] private Sprite spadeSprite;
    [SerializeField] private Sprite wrenchSprite;
    [SerializeField] private Sprite workingSprite;
    [SerializeField] private Sprite disturbedSprite;

    [Header("Guard Status Sprites")]
    [SerializeField] private Sprite attackingSprite;
    [SerializeField] private Sprite sleepingSprite;
    [SerializeField] private Sprite warningSprite;

    [Header("Rendering")]
    [SerializeField] private int overlaySortingOrder = 100;
    [SerializeField, Min(0.02f)] private float refreshInterval = 0.1f;

    private readonly List<SpriteRenderer> giantResourceBars = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> giantHealthBars = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> workerBatteryBars = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> workerIntegrityBars = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> guardBatteryBars = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> guardIntegrityBars = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> flyIndicators = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> observerDetectedOverlay = new List<SpriteRenderer>();
    private readonly List<SpriteRenderer> observerEnergyBars = new List<SpriteRenderer>();

    private SpriteRenderer workerSpadeIcon;
    private SpriteRenderer workerWrenchIcon;
    private SpriteRenderer workerWorkingIcon;
    private SpriteRenderer workerDisturbedIcon;
    private SpriteRenderer guardAttackingIcon;
    private SpriteRenderer guardWrenchIcon;
    private SpriteRenderer guardSleepingIcon;
    private SpriteRenderer guardWarningIcon;
    private SpriteRenderer observerCheersIcon;
    private SpriteRenderer observerShockedIcon;
    private SpriteRenderer observerEntryAnnouncement;

    private SpriteRenderer backgroundRenderer;
    private GiantFly giantFly;
    private ObserverBotManager observerBotManager;
    private double nextRefreshTime;

    private void Awake()
    {
        backgroundRenderer = GetComponent<SpriteRenderer>();
        BuildDisplay();
        RefreshDisplay();
    }

    private void Update()
    {
        if (Time.unscaledTimeAsDouble < nextRefreshTime) return;
        nextRefreshTime = Time.unscaledTimeAsDouble + refreshInterval;
        RefreshDisplay();
    }

    private void BuildDisplay()
    {
        if (backgroundRenderer.sprite == null || barSprite == null || flySprite == null) return;

        // Pixel positions are measured from the lower-left of the 512 x 288 background.
        Sprite giantBarSprite = redBarSprite != null ? redBarSprite : barSprite;
        BuildBarRow("Giant Resource", new Vector2(61f, 18f), giantResourceBars, giantBarSprite);
        BuildBarRow("Giant Health", new Vector2(61f, 8f), giantHealthBars, giantBarSprite);
        BuildBarRow("Worker Battery", new Vector2(163f, 18f), workerBatteryBars);
        BuildBarRow("Worker Integrity", new Vector2(163f, 8f), workerIntegrityBars);
        BuildBarRow("Guard Battery", new Vector2(265f, 18f), guardBatteryBars);
        BuildBarRow("Guard Integrity", new Vector2(265f, 8f), guardIntegrityBars);
        // Observer energy uses its dedicated bar_blue.png while draining and recharging.
        BuildBarRow("Observer Energy", new Vector2(367f, 18f), observerEnergyBars, observerEnergyBarSprite);
        foreach (SpriteRenderer energyBar in observerEnergyBars)
            if (energyBar != null) energyBar.sortingOrder = overlaySortingOrder + 1;

        Transform flyRoot = CreateGroup("Giant Fly Indicators");
        for (int i = 0; i < 3; i++)
            flyIndicators.Add(CreateRenderer("fly", flySprite, new Vector2(48f + i * 13f, 26f), flyRoot));

        BuildAgentStatusIcons();

        if (observerEntryAnnouncementSprite != null)
        {
            Transform announcementRoot = CreateGroup("Observer Entry Announcement");
            observerEntryAnnouncement = CreateRenderer(
                "observer detected",
                observerEntryAnnouncementSprite,
                Vector2.zero,
                announcementRoot);
            observerEntryAnnouncement.sortingOrder = overlaySortingOrder + 3;
            observerEntryAnnouncement.enabled = false;
        }

        Transform observerRoot = CreateGroup("Observer Detected Overlay");
        if (observerDetectedSprites != null)
        {
            Vector2 overlayOrigin = new Vector2(312f, 6f);
            foreach (Sprite sprite in observerDetectedSprites)
            {
                if (sprite == null) continue;
                Vector2 pieceOrigin = overlayOrigin + sprite.rect.position;
                observerDetectedOverlay.Add(CreateRenderer(sprite.name, sprite, pieceOrigin, observerRoot));
            }
        }
    }

    private void BuildAgentStatusIcons()
    {
        Transform workerRoot = CreateGroup("Worker Status Icons");
        workerSpadeIcon = CreateOptionalRenderer("spade", spadeSprite, new Vector2(150f, 26f), workerRoot);
        workerWrenchIcon = CreateOptionalRenderer("wrench", wrenchSprite, new Vector2(163f, 26f), workerRoot);
        workerWorkingIcon = CreateOptionalRenderer("working", workingSprite, new Vector2(176f, 26f), workerRoot);
        workerDisturbedIcon = CreateOptionalRenderer("disturbed", disturbedSprite, new Vector2(189f, 26f), workerRoot);

        Transform guardRoot = CreateGroup("Guard Status Icons");
        guardAttackingIcon = CreateOptionalRenderer("attacking", attackingSprite, new Vector2(252f, 26f), guardRoot);
        guardWrenchIcon = CreateOptionalRenderer("wrench", wrenchSprite, new Vector2(265f, 26f), guardRoot);
        guardSleepingIcon = CreateOptionalRenderer("sleeping", sleepingSprite, new Vector2(278f, 26f), guardRoot);
        guardWarningIcon = CreateOptionalRenderer("warning", warningSprite, new Vector2(291f, 26f), guardRoot);

        Transform observerRoot = CreateGroup("Observer Status Icons");
        observerCheersIcon = CreateOptionalRenderer("cheers", cheersSprite, new Vector2(354f, 26f), observerRoot);
        observerShockedIcon = CreateOptionalRenderer("shocked", shockedSprite, new Vector2(367f, 26f), observerRoot);
    }

    private void BuildBarRow(string groupName, Vector2 firstBarOrigin, List<SpriteRenderer> output, Sprite rowSprite = null)
    {
        if (rowSprite == null) rowSprite = barSprite;
        Transform root = CreateGroup(groupName);
        for (int i = 0; i < SegmentCount; i++)
            output.Add(CreateRenderer("bar", rowSprite, firstBarOrigin + Vector2.right * (i * 4f), root));
    }

    private Transform CreateGroup(string groupName)
    {
        GameObject group = new GameObject(groupName);
        group.transform.SetParent(transform, false);
        return group.transform;
    }

    private SpriteRenderer CreateRenderer(string objectName, Sprite sprite, Vector2 lowerLeftPixel, Transform parent)
    {
        GameObject item = new GameObject(objectName);
        item.transform.SetParent(parent, false);

        Vector2 backgroundPivot = backgroundRenderer.sprite.pivot;
        float backgroundPixelsPerUnit = backgroundRenderer.sprite.pixelsPerUnit;
        Vector2 pivotWorldOffset = sprite.pivot / sprite.pixelsPerUnit;
        Vector2 localPosition = (lowerLeftPixel - backgroundPivot) / backgroundPixelsPerUnit + pivotWorldOffset;
        item.transform.localPosition = new Vector3(localPosition.x, localPosition.y, -0.01f);

        SpriteRenderer renderer = item.AddComponent<SpriteRenderer>();
        renderer.sprite = sprite;
        renderer.sortingLayerID = backgroundRenderer.sortingLayerID;
        renderer.sortingOrder = overlaySortingOrder;
        return renderer;
    }

    private SpriteRenderer CreateOptionalRenderer(string objectName, Sprite sprite, Vector2 lowerLeftPixel, Transform parent)
    {
        if (sprite == null) return null;

        SpriteRenderer renderer = CreateRenderer(objectName, sprite, lowerLeftPixel, parent);
        renderer.sortingOrder = overlaySortingOrder + 1;
        return renderer;
    }

    private void RefreshDisplay()
    {
        // The display is built once; refreshes only toggle cached renderers to avoid allocations.
        if (giantFly == null) giantFly = FindFirstObjectByType<GiantFly>();

        int activeFlyCount = giantFly != null ? giantFly.ActiveFlyCount : CountLivingFlies();
        SetVisibleCount(flyIndicators, activeFlyCount);
        float colonyHealthRatio = giantFly != null ? giantFly.ColonyHealthRatio : activeFlyCount / 3f;
        SetVisibleCount(giantHealthBars, Mathf.RoundToInt(Mathf.Clamp01(colonyHealthRatio) * SegmentCount));

        float resourceRatio = giantFly != null && giantFly.StoneCapacity > 0
            ? giantFly.StoredStone / (float)giantFly.StoneCapacity
            : 0f;
        SetVisibleCount(giantResourceBars, Mathf.FloorToInt(Mathf.Clamp01(resourceRatio) * SegmentCount));

        WorkerBot worker = WorkerBot.Instance;
        SetVisibleCount(workerBatteryBars, ToRobotSegments(worker != null ? worker.currentBattery : 0f, worker != null ? worker.maxBattery : 0f));
        SetVisibleCount(workerIntegrityBars, ToRobotSegments(worker != null ? worker.currentIntegrity : 0f, worker != null ? worker.maximumIntegrity : 0f));
        RefreshWorkerStatus(worker);

        GuardBot guard = GuardBot.Instance;
        SetVisibleCount(guardBatteryBars, ToRobotSegments(guard != null ? guard.currentBattery : 0f, guard != null ? guard.maxBattery : 0f));
        SetVisibleCount(guardIntegrityBars, ToRobotSegments(guard != null ? guard.currentIntegrity : 0f, guard != null ? guard.maximumIntegrity : 0f));
        RefreshGuardStatus(guard);

        if (observerBotManager == null)
            observerBotManager = FindFirstObjectByType<ObserverBotManager>();
        bool entryAnnouncementActive = observerBotManager != null &&
                                       observerBotManager.IsEntryAnnouncementActive();
        float entryBlinkInterval = Mathf.Max(0.05f, observerEntryBlinkInterval);
        bool entryBlinkVisible = Time.unscaledTimeAsDouble % (entryBlinkInterval * 2.0) < entryBlinkInterval;
        SetVisible(observerEntryAnnouncement, entryAnnouncementActive && entryBlinkVisible);

        // First entry still waits until the robot is genuinely in the scene.
        // After that, keep the panel visible through a battery return and Base
        // recharge while the same viewer remains present.
        bool observerDetected = observerBotManager != null &&
                                observerBotManager.ShouldShowObserverStatus();
        SetVisible(observerDetectedOverlay, observerDetected);

        float observerEnergy = observerBotManager != null ? observerBotManager.GetEnergyRatio() : 0f;
        int observerEnergySegments = observerDetected
            ? Mathf.CeilToInt(Mathf.Clamp01(observerEnergy) * SegmentCount)
            : 0;
        SetVisibleCount(observerEnergyBars, observerEnergySegments);

        ObserverBot.UiReaction observerReaction = ObserverBot.ActiveUiReaction;
        SetVisible(observerCheersIcon, observerDetected && observerReaction == ObserverBot.UiReaction.Cheers);
        SetVisible(observerShockedIcon, observerDetected && observerReaction == ObserverBot.UiReaction.Shocked);
    }

    private void RefreshWorkerStatus(WorkerBot worker)
    {
        bool exists = worker != null;
        bool selfRepair = exists &&
                          worker.currentIntegrity < worker.maximumIntegrity &&
                          (worker.currentState == WorkerBot.WorkerState.MovingToRepair ||
                           worker.currentState == WorkerBot.WorkerState.Repairing);
        bool stationRepair = exists &&
                             (worker.currentState == WorkerBot.WorkerState.MovingToBatteryRepair ||
                              worker.currentState == WorkerBot.WorkerState.RepairingBattery);
        bool needsRepair = selfRepair || stationRepair;
        bool repairingNow = exists &&
                            (worker.currentState == WorkerBot.WorkerState.Repairing ||
                             worker.currentState == WorkerBot.WorkerState.RepairingBattery);
        bool disturbed = exists &&
                         (worker.isHarassed ||
                          worker.currentState == WorkerBot.WorkerState.Fleeing ||
                          needsRepair);
        bool miningNow = exists && worker.currentState == WorkerBot.WorkerState.Mining;

        SetVisible(workerWorkingIcon, exists && !disturbed);
        SetVisible(workerDisturbedIcon, disturbed);
        SetVisible(workerSpadeIcon, miningNow && !needsRepair);
        SetVisible(workerWrenchIcon, repairingNow);
    }

    private void RefreshGuardStatus(GuardBot guard)
    {
        bool exists = guard != null;
        bool needsRepair = exists &&
                           guard.currentIntegrity < guard.maximumIntegrity &&
                           (guard.currentState == GuardBot.GuardState.MovingToRepair ||
                            guard.currentState == GuardBot.GuardState.Repairing);
        bool repairingNow = needsRepair && guard.currentState == GuardBot.GuardState.Repairing;
        bool warning = exists && !needsRepair &&
                       (guard.currentState == GuardBot.GuardState.Waking ||
                        guard.currentState == GuardBot.GuardState.StandingWatch ||
                        guard.currentState == GuardBot.GuardState.LookingAround ||
                        guard.currentState == GuardBot.GuardState.WatchingAfterConflict);

        bool committedToAttack = exists && !needsRepair &&
                                 (guard.currentState == GuardBot.GuardState.MovingToThreat ||
                                  guard.currentState == GuardBot.GuardState.DrivingOffThreat);
        SetVisible(guardAttackingIcon, committedToAttack);
        SetVisible(guardWrenchIcon, repairingNow);
        SetVisible(guardSleepingIcon, exists && !needsRepair && guard.currentState == GuardBot.GuardState.Sleeping);
        SetVisible(guardWarningIcon, warning);
    }

    private static int ToRobotSegments(float current, float maximum)
    {
        if (maximum <= 0f || current <= 0f) return 0;
        return Mathf.Clamp(Mathf.CeilToInt(current / maximum * SegmentCount), 1, SegmentCount);
    }

    private static int CountLivingFlies()
    {
        int count = 0;
        foreach (AlienFly fly in AlienFly.ActiveInstances)
            if (fly != null && !fly.IsDead) count++;
        return count;
    }

    private static void SetVisibleCount(List<SpriteRenderer> renderers, int visibleCount)
    {
        visibleCount = Mathf.Clamp(visibleCount, 0, renderers.Count);
        for (int i = 0; i < renderers.Count; i++)
            if (renderers[i] != null) renderers[i].enabled = i < visibleCount;
    }

    private static void SetVisible(List<SpriteRenderer> renderers, bool visible)
    {
        foreach (SpriteRenderer renderer in renderers)
            if (renderer != null) renderer.enabled = visible;
    }

    private static void SetVisible(SpriteRenderer renderer, bool visible)
    {
        if (renderer != null) renderer.enabled = visible;
    }

    private void OnValidate()
    {
        refreshInterval = Mathf.Max(0.02f, refreshInterval);
        observerEntryBlinkInterval = Mathf.Max(0.05f, observerEntryBlinkInterval);
    }
}
