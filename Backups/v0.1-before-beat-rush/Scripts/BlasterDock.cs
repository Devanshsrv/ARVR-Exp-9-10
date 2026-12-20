using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRTargetRush
{
    /// <summary>
    /// Returns the blaster to its stand on the shooting station shortly after it is released,
    /// so a dropped weapon never ends up out of reach of a stationary player.
    /// </summary>
    [RequireComponent(typeof(XRGrabInteractable))]
    public class BlasterDock : MonoBehaviour
    {
        [SerializeField] Transform dockPoint;
        [SerializeField] float returnDelay = 0.6f;
        [SerializeField] float returnDuration = 0.25f;

        XRGrabInteractable grab;
        Rigidbody body;
        float returnAt = -1f;
        float lerpT = -1f;
        Vector3 fromPos;
        Quaternion fromRot;

        void Awake()
        {
            grab = GetComponent<XRGrabInteractable>();
            body = GetComponent<Rigidbody>();
        }

        void Start()
        {
            if (dockPoint != null) transform.SetPositionAndRotation(dockPoint.position, dockPoint.rotation);
        }

        void OnEnable()
        {
            grab.selectEntered.AddListener(OnGrabbed);
            grab.selectExited.AddListener(OnReleased);
        }

        void OnDisable()
        {
            grab.selectEntered.RemoveListener(OnGrabbed);
            grab.selectExited.RemoveListener(OnReleased);
        }

        void OnGrabbed(SelectEnterEventArgs args)
        {
            returnAt = -1f;
            lerpT = -1f;
        }

        void OnReleased(SelectExitEventArgs args)
        {
            if (!grab.isSelected) returnAt = Time.time + returnDelay;
        }

        void Update()
        {
            if (dockPoint == null || grab.isSelected) return;

            if (returnAt > 0f && Time.time >= returnAt)
            {
                returnAt = -1f;
                lerpT = 0f;
                fromPos = transform.position;
                fromRot = transform.rotation;
                if (body != null && !body.isKinematic)
                {
                    body.velocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
            }

            if (lerpT >= 0f)
            {
                lerpT += Time.deltaTime / Mathf.Max(0.01f, returnDuration);
                float t = Mathf.SmoothStep(0f, 1f, lerpT);
                transform.SetPositionAndRotation(Vector3.Lerp(fromPos, dockPoint.position, t),
                    Quaternion.Slerp(fromRot, dockPoint.rotation, t));
                if (lerpT >= 1f) lerpT = -1f;
            }
        }
    }
}
