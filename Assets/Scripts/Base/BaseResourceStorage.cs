using UnityEngine;

/// <summary>
/// Stores the non-negative metal and stone totals delivered to the robot base.
/// </summary>
[DisallowMultipleComponent]
public class BaseResourceStorage : MonoBehaviour
{
    [SerializeField, Min(0)] private int storedMetal;
    [SerializeField, Min(0)] private int storedStone;

    public int StoredMetal => storedMetal;
    public int StoredStone => storedStone;

    public void StoreMetal(int amount) => storedMetal += Mathf.Max(0, amount);
    public void StoreStone(int amount) => storedStone += Mathf.Max(0, amount);

    public bool TryTakeMetal(int amount)
    {
        // Treat invalid requests as no-ops and preserve the stored total on failure.
        amount = Mathf.Max(0, amount);
        if (storedMetal < amount) return false;
        storedMetal -= amount;
        return true;
    }
}
