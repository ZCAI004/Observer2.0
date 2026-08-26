using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tracks a regenerative resource deposit and exposes shared lookup helpers to harvesting agents.
/// </summary>
[DisallowMultipleComponent]
public class ResourceNode : MonoBehaviour
{
    public enum ResourceType { Stone, Metal }

    private static readonly List<ResourceNode> activeNodes = new List<ResourceNode>();

    [SerializeField] private ResourceType resourceType;
    [SerializeField, Min(1)] private int capacity = 8;
    [SerializeField, Min(0)] private int currentAmount = 8;
    [SerializeField, Min(0.1f)] private float regenerationInterval = 12f;
    [SerializeField, Min(1)] private int regenerationAmount = 1;

    private float regenerationTimer;

    public ResourceType Type => resourceType;
    public int CurrentAmount => currentAmount;
    public int Capacity => capacity;
    public bool HasResources => currentAmount > 0;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetActiveNodes() => activeNodes.Clear();

    private void OnEnable()
    {
        if (!activeNodes.Contains(this)) activeNodes.Add(this);
        currentAmount = Mathf.Clamp(currentAmount, 0, capacity);
        regenerationTimer = regenerationInterval;
    }

    private void OnDisable() => activeNodes.Remove(this);

    private void Update()
    {
        // Regeneration pauses at capacity and restarts from a full interval after each tick.
        if (currentAmount >= capacity) return;
        regenerationTimer -= Time.deltaTime;
        if (regenerationTimer > 0f) return;
        currentAmount = Mathf.Min(capacity, currentAmount + regenerationAmount);
        regenerationTimer = regenerationInterval;
    }

    public bool TryHarvest(int amount)
    {
        amount = Mathf.Max(1, amount);
        if (currentAmount < amount) return false;
        currentAmount -= amount;
        if (currentAmount < capacity && regenerationTimer <= 0f)
            regenerationTimer = regenerationInterval;
        return true;
    }

    public static ResourceNode FindNearestAvailable(ResourceType type, float worldX)
    {
        // The registry avoids a scene-wide object search every time an agent chooses a target.
        ResourceNode best = null;
        float bestDistance = float.MaxValue;
        foreach (ResourceNode node in activeNodes)
        {
            if (node == null || node.resourceType != type || !node.HasResources) continue;
            float distance = Mathf.Abs(node.transform.position.x - worldX);
            if (distance < bestDistance) { best = node; bestDistance = distance; }
        }
        return best;
    }

    public static ResourceNode FindRandomAvailable(ResourceType type)
    {
        // Select by index so depleted or disabled nodes never bias the random choice.
        int availableCount = 0;
        foreach (ResourceNode node in activeNodes)
        {
            if (node != null && node.resourceType == type && node.HasResources)
                availableCount++;
        }

        if (availableCount == 0)
            return null;

        int selectedIndex = Random.Range(0, availableCount);
        foreach (ResourceNode node in activeNodes)
        {
            if (node == null || node.resourceType != type || !node.HasResources)
                continue;
            if (selectedIndex-- == 0)
                return node;
        }

        return null;
    }

    private void OnValidate()
    {
        capacity = Mathf.Max(1, capacity);
        currentAmount = Mathf.Clamp(currentAmount, 0, capacity);
        regenerationInterval = Mathf.Max(0.1f, regenerationInterval);
        regenerationAmount = Mathf.Max(1, regenerationAmount);
    }
}
