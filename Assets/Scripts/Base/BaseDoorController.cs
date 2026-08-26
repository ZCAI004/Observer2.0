using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Serializes robot entry and exit requests so multiple agents can safely share one animated door.
/// </summary>
[DisallowMultipleComponent]
public class BaseDoorController : MonoBehaviour
{
    private static readonly int IsOpenHash = Animator.StringToHash("isOpen");

    [Header("References")]
    [SerializeField] private Animator animator;
    [SerializeField] private Transform doorway;

    [Header("Timing")]
    [SerializeField, Min(0f)] private float openingDuration = 1.25f;
    [SerializeField, Min(0f)] private float passageDuration = 0.7f;
    [SerializeField, Min(0f)] private float closingDuration = 0.5f;

    private readonly Queue<DoorRequest> requests = new Queue<DoorRequest>();
    private readonly HashSet<int> pendingEntryRequests = new HashSet<int>();
    private readonly HashSet<int> pendingExitRequests = new HashSet<int>();
    private Coroutine doorRoutine;

    public Vector3 DoorwayPosition => doorway != null ? doorway.position : transform.position;
    public bool IsBusy => doorRoutine != null;

    private sealed class DoorRequest
    {
        public MonoBehaviour behaviour;
        public IBaseDoorAgent agent;
        public bool enteringBase;
        public int instanceId;
    }

    private void Awake()
    {
        if (animator == null)
            animator = GetComponent<Animator>();
    }

    public bool RequestExit(MonoBehaviour behaviour)
    {
        return QueueRequest(behaviour, false);
    }

    public bool RequestEntry(MonoBehaviour behaviour)
    {
        return QueueRequest(behaviour, true);
    }

    private bool QueueRequest(MonoBehaviour behaviour, bool enteringBase)
    {
        IBaseDoorAgent agent = behaviour as IBaseDoorAgent;
        if (!isActiveAndEnabled || behaviour == null || agent == null || !agent.CanUseBaseDoor)
            return false;

        int instanceId = behaviour.GetInstanceID();
        HashSet<int> pendingRequests = enteringBase ? pendingEntryRequests : pendingExitRequests;
        // Treat an identical queued request as already accepted. This prevents
        // repeated Update calls or delayed callbacks from duplicating a passage.
        if (!pendingRequests.Add(instanceId))
            return true;

        requests.Enqueue(new DoorRequest
        {
            behaviour = behaviour,
            agent = agent,
            enteringBase = enteringBase,
            instanceId = instanceId
        });

        if (doorRoutine == null)
            doorRoutine = StartCoroutine(ProcessQueue());

        return true;
    }

    private IEnumerator ProcessQueue()
    {
        // Requests are processed sequentially so animation and doorway callbacks cannot overlap.
        while (requests.Count > 0)
        {
            DoorRequest request = requests.Dequeue();
            if (!CanProcessRequest(request))
            {
                ForgetRequest(request);
                continue;
            }

            if (animator != null)
                animator.SetBool(IsOpenHash, true);

            yield return new WaitForSeconds(openingDuration);

            if (CanProcessRequest(request))
            {
                try
                {
                    request.agent.OnBaseDoorOpened(request.enteringBase);
                }
                catch (Exception exception)
                {
                    // One broken Agent must never stop the shared door queue.
                    Debug.LogException(exception, request.behaviour);
                }
            }

            yield return new WaitForSeconds(passageDuration);

            if (animator != null)
                animator.SetBool(IsOpenHash, false);

            yield return new WaitForSeconds(closingDuration);
            ForgetRequest(request);
        }

        doorRoutine = null;
    }

    private static bool CanProcessRequest(DoorRequest request)
    {
        if (request.behaviour == null || request.agent == null)
            return false;

        try
        {
            return request.agent.CanUseBaseDoor;
        }
        catch (Exception exception)
        {
            Debug.LogException(exception, request.behaviour);
            return false;
        }
    }

    private void ForgetRequest(DoorRequest request)
    {
        HashSet<int> pendingRequests = request.enteringBase ? pendingEntryRequests : pendingExitRequests;
        pendingRequests.Remove(request.instanceId);
    }

    private void OnDisable()
    {
        requests.Clear();
        pendingEntryRequests.Clear();
        pendingExitRequests.Clear();
        doorRoutine = null;
        if (animator != null)
            animator.SetBool(IsOpenHash, false);
    }

    private void OnValidate()
    {
        openingDuration = Mathf.Max(0f, openingDuration);
        passageDuration = Mathf.Max(0f, passageDuration);
        closingDuration = Mathf.Max(0f, closingDuration);
    }
}
