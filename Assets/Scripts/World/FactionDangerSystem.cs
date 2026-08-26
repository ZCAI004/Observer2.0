using UnityEngine;

/// <summary>
/// Aggregates short-lived threat reports into readable danger levels for both factions.
/// </summary>
[DisallowMultipleComponent]
public class FactionDangerSystem : MonoBehaviour
{
    public enum Faction { Robots, Flies }
    public enum DangerLevel { Safe, Alert, High, Critical }

    public static FactionDangerSystem Instance { get; private set; }

    [SerializeField] private DangerLevel robotDangerLevel;
    [SerializeField] private DangerLevel flyDangerLevel;
    [SerializeField, Min(0.1f)] private float dangerMemory = 8f;

    private float robotThreat;
    private float flyThreat;

    public DangerLevel RobotDangerLevel => robotDangerLevel;
    public DangerLevel FlyDangerLevel => flyDangerLevel;
    public bool HasRecentRobotDanger => robotThreat > 0.01f;

    private void Awake() { Instance = this; }
    private void OnDestroy() { if (Instance == this) Instance = null; }

    private void Update()
    {
        // Explicit reports decay over time, while each active fly contributes a live ambient threat.
        float safeDangerMemory = Mathf.Max(0.1f, dangerMemory);
        robotThreat = Mathf.Max(0f, robotThreat - Time.deltaTime / safeDangerMemory);
        flyThreat = Mathf.Max(0f, flyThreat - Time.deltaTime / safeDangerMemory);
        robotDangerLevel = ConvertLevel(robotThreat + AlienFly.ActiveInstances.Count * 0.35f);
        flyDangerLevel = ConvertLevel(flyThreat);
    }

    public void ReportDanger(Faction endangeredFaction, float amount = 1f)
    {
        if (endangeredFaction == Faction.Robots) robotThreat += Mathf.Max(0f, amount);
        else flyThreat += Mathf.Max(0f, amount);
    }

    private static DangerLevel ConvertLevel(float value)
    {
        // Centralized thresholds keep every UI consumer on the same four-level scale.
        if (value >= 3f) return DangerLevel.Critical;
        if (value >= 2f) return DangerLevel.High;
        if (value >= 0.5f) return DangerLevel.Alert;
        return DangerLevel.Safe;
    }

    private void OnValidate()
    {
        dangerMemory = Mathf.Max(0.1f, dangerMemory);
    }
}
