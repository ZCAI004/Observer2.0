using UnityEngine;

/// <summary>
/// Animates a background sprite as either a seamless horizontal loop or an occasional flyby.
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class BackgroundMotion : MonoBehaviour
{
    public enum MotionMode
    {
        Looping,
        Flyby
    }

    [Header("Motion")]
    [SerializeField] private MotionMode mode = MotionMode.Flyby;
    [SerializeField] private float direction = 1f;
    [SerializeField, Min(0.01f)] private float speed = 1f;

    [Header("Flyby")]
    [SerializeField, Min(0f)] private float interval = 5f;
    [SerializeField, Min(0f)] private float startDelay = 0f;
    [SerializeField, Min(0f)] private float edgePadding = 0.5f;

    private SpriteRenderer primaryRenderer;
    private Transform loopCopy;
    private Camera targetCamera;
    private float spriteWidth;
    private Vector3 originalPosition;
    private float waitTimer;
    private bool isFlying;

    private float DirectionSign => direction >= 0f ? 1f : -1f;

    private void Awake()
    {
        primaryRenderer = GetComponent<SpriteRenderer>();
        targetCamera = Camera.main;
        originalPosition = transform.position;

        if (primaryRenderer.sprite == null || targetCamera == null)
        {
            enabled = false;
            return;
        }

        spriteWidth = primaryRenderer.sprite.bounds.size.x * Mathf.Abs(transform.lossyScale.x);

        if (mode == MotionMode.Looping)
        {
            CreateLoopCopy();
        }
        else
        {
            primaryRenderer.enabled = false;
            waitTimer = startDelay;
        }
    }

    private void Update()
    {
        if (mode == MotionMode.Looping)
        {
            UpdateLoopingMotion();
        }
        else
        {
            UpdateFlybyMotion();
        }
    }

    private void CreateLoopCopy()
    {
        // A sibling copy provides continuous coverage while the original wraps around.
        GameObject copyObject = new GameObject(gameObject.name + " Loop Copy");
        loopCopy = copyObject.transform;
        loopCopy.SetParent(transform.parent, true);
        loopCopy.position = transform.position - Vector3.right * DirectionSign * spriteWidth;
        loopCopy.rotation = transform.rotation;
        loopCopy.localScale = transform.localScale;

        SpriteRenderer copyRenderer = copyObject.AddComponent<SpriteRenderer>();
        copyRenderer.sprite = primaryRenderer.sprite;
        copyRenderer.color = primaryRenderer.color;
        copyRenderer.sharedMaterial = primaryRenderer.sharedMaterial;
        copyRenderer.sortingLayerID = primaryRenderer.sortingLayerID;
        copyRenderer.sortingOrder = primaryRenderer.sortingOrder;
        copyRenderer.flipX = primaryRenderer.flipX;
        copyRenderer.flipY = primaryRenderer.flipY;
    }

    private void UpdateLoopingMotion()
    {
        if (loopCopy == null)
            return;

        float movement = DirectionSign * speed * Time.deltaTime;
        transform.position += Vector3.right * movement;
        loopCopy.position += Vector3.right * movement;

        float leftEdge = CameraLeft;
        float rightEdge = CameraRight;
        float halfWidth = spriteWidth * 0.5f;

        if (DirectionSign > 0f)
        {
            if (transform.position.x - halfWidth > rightEdge)
                SetWorldX(transform, loopCopy.position.x - spriteWidth);

            if (loopCopy.position.x - halfWidth > rightEdge)
                SetWorldX(loopCopy, transform.position.x - spriteWidth);
        }
        else
        {
            if (transform.position.x + halfWidth < leftEdge)
                SetWorldX(transform, loopCopy.position.x + spriteWidth);

            if (loopCopy.position.x + halfWidth < leftEdge)
                SetWorldX(loopCopy, transform.position.x + spriteWidth);
        }
    }

    private void UpdateFlybyMotion()
    {
        // Flybys sleep off-screen between passes and reset their delay after leaving the camera.
        if (!isFlying)
        {
            waitTimer -= Time.deltaTime;
            if (waitTimer <= 0f)
                BeginFlyby();

            return;
        }

        transform.position += Vector3.right * (DirectionSign * speed * Time.deltaTime);

        bool leftScreen = DirectionSign > 0f
            ? primaryRenderer.bounds.min.x > CameraRight + edgePadding
            : primaryRenderer.bounds.max.x < CameraLeft - edgePadding;

        if (leftScreen)
        {
            isFlying = false;
            primaryRenderer.enabled = false;
            waitTimer = interval;
        }
    }

    private void BeginFlyby()
    {
        // The Inspector position is the authored start point for every pass.
        // This keeps manually composed full-canvas sprites aligned with the background.
        transform.position = originalPosition;
        primaryRenderer.enabled = true;
        isFlying = true;
    }

    private float CameraLeft => targetCamera.transform.position.x - targetCamera.orthographicSize * targetCamera.aspect;
    private float CameraRight => targetCamera.transform.position.x + targetCamera.orthographicSize * targetCamera.aspect;

    private static void SetWorldX(Transform target, float worldX)
    {
        Vector3 position = target.position;
        position.x = worldX;
        target.position = position;
    }

    private void OnDestroy()
    {
        if (loopCopy != null)
            Destroy(loopCopy.gameObject);
    }

    private void OnValidate()
    {
        direction = direction >= 0f ? 1f : -1f;
        speed = Mathf.Max(0.01f, speed);
        interval = Mathf.Max(0f, interval);
        startDelay = Mathf.Max(0f, startDelay);
        edgePadding = Mathf.Max(0f, edgePadding);
    }
}
