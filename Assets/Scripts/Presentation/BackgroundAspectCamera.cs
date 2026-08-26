using UnityEngine;

/// <summary>
/// Fits an orthographic camera to the reference background while preserving its aspect ratio.
/// </summary>
[RequireComponent(typeof(Camera))]
public class BackgroundAspectCamera : MonoBehaviour
{
    [SerializeField, Min(1)] private int backgroundWidth = 512;
    [SerializeField, Min(1)] private int backgroundHeight = 288;
    [SerializeField, Min(0.01f)] private float pixelsPerUnit = 16f;

    private Camera targetCamera;
    private int lastScreenWidth;
    private int lastScreenHeight;

    private void Awake()
    {
        targetCamera = GetComponent<Camera>();
        ApplyBackgroundFraming();
    }

    private void Update()
    {
        // Reframe only when the game view changes instead of recalculating every rendered frame.
        if (Screen.width != lastScreenWidth || Screen.height != lastScreenHeight)
            ApplyBackgroundFraming();
    }

    private void ApplyBackgroundFraming()
    {
        if (targetCamera == null)
            targetCamera = GetComponent<Camera>();

        lastScreenWidth = Mathf.Max(1, Screen.width);
        lastScreenHeight = Mathf.Max(1, Screen.height);

        // Letterbox or pillarbox the viewport without stretching the authored pixel artwork.
        float targetAspect = (float)backgroundWidth / backgroundHeight;
        float windowAspect = (float)lastScreenWidth / lastScreenHeight;
        float heightScale = windowAspect / targetAspect;

        Rect viewport = new Rect(0f, 0f, 1f, 1f);

        if (heightScale < 1f)
        {
            viewport.height = heightScale;
            viewport.y = (1f - heightScale) * 0.5f;
        }
        else
        {
            viewport.width = 1f / heightScale;
            viewport.x = (1f - viewport.width) * 0.5f;
        }

        targetCamera.rect = viewport;
        targetCamera.orthographicSize = backgroundHeight / pixelsPerUnit * 0.5f;
    }

    private void OnValidate()
    {
        backgroundWidth = Mathf.Max(1, backgroundWidth);
        backgroundHeight = Mathf.Max(1, backgroundHeight);
        pixelsPerUnit = Mathf.Max(0.01f, pixelsPerUnit);
    }
}
