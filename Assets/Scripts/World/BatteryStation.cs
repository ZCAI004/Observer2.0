using UnityEngine;

/// <summary>
/// Grants charging access, models wear after use, and coordinates repairs with the worker.
/// </summary>
[DisallowMultipleComponent]
public class BatteryStation : MonoBehaviour
{
    [SerializeField, Range(0f, 1f)] private float damageChancePerCharge = 0.33f;
    [SerializeField, Min(0.1f)] private float repairDuration = 5f;
    [SerializeField] private bool isDamaged;

    public bool IsDamaged => isDamaged;
    public float RepairDuration => repairDuration;

    public bool TryBeginCharging()
    {
        return !isDamaged;
    }

    public void CompleteChargingUse()
    {
        // Damage is rolled only after a successful charge, never when access is refused.
        if (isDamaged || Random.value >= damageChancePerCharge)
            return;

        isDamaged = true;
        WorkerBot.Instance?.RequestBatteryRepair();
    }

    public void Repair()
    {
        if (!isDamaged) return;
        isDamaged = false;
        // The guard may have gone to sleep while the charger was unavailable.
        GuardBot.Instance?.OnBatteryStationRepaired();
    }

    private void OnValidate()
    {
        damageChancePerCharge = Mathf.Clamp01(damageChancePerCharge);
        repairDuration = Mathf.Max(0.1f, repairDuration);
    }
}
