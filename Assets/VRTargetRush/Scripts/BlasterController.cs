using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;

namespace VRTargetRush
{
    /// <summary>
    /// Handheld raycast blaster.
    /// Fire: the XR Grab Interactable "Activate" event (trigger, via the XRI Default Input Actions on the controller).
    /// Reload: primary/secondary face button (A/B/X/Y) on any XR controller; in the XR Device Simulator these are B / N.
    /// </summary>
    public enum Hand { None, Left, Right }

    [RequireComponent(typeof(XRGrabInteractable))]
    public class BlasterController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] Transform muzzle;
        [SerializeField] GameObject muzzleFlash;
        [SerializeField] LineRenderer tracer;
        [SerializeField] LineRenderer laserSight;
        [SerializeField] TextMeshPro ammoDisplay;
        [SerializeField] EffectsManager effects;
        [SerializeField] AudioManager audioManager;
        [Tooltip("Optional: Beat Rush rhythm grading.")]
        [SerializeField] RhythmScoring rhythmScoring;

        [Header("Shooting")]
        [SerializeField] float range = 60f;
        [SerializeField] LayerMask hitMask = ~0;
        [SerializeField] float fireCooldown = 0.12f;
        [SerializeField] float flashDuration = 0.05f;
        [SerializeField] float tracerDuration = 0.06f;
        [SerializeField] float laserMaxLength = 20f;
        [SerializeField] Color laserColor = new Color(0.2f, 0.9f, 1f, 0.55f);
        [SerializeField] Color laserTargetColor = new Color(0.3f, 1f, 0.4f, 0.8f);
        [SerializeField] Color laserPenaltyColor = new Color(1f, 0.2f, 0.2f, 0.8f);

        [Header("Ammo")]
        [SerializeField] int magazineSize = 10;
        [SerializeField] float reloadDuration = 1.0f;

        [Header("Input")]
        [Tooltip("Reload button(s). Defaults to primary/secondary button on any XR controller if left empty.")]
        [SerializeField] InputAction reloadAction = new InputAction("Reload", InputActionType.Button);

        [Header("Haptics")]
        [SerializeField] float fireHapticAmplitude = 0.45f;
        [SerializeField] float fireHapticDuration = 0.06f;
        [SerializeField] float reloadHapticAmplitude = 0.25f;

        public int Ammo { get; private set; }
        public int MagazineSize => magazineSize;
        public bool IsReloading { get; private set; }
        public bool IsHeld => holder != null;
        /// <summary>Beat Rush rule: no ammo use and no reloading. Off in the normal modes.</summary>
        public bool UnlimitedAmmo { get; private set; }
        /// <summary>Which hand is holding this blaster (None when docked).</summary>
        public Hand HeldHand { get; private set; }
        public float ReloadProgress => IsReloading ? Mathf.Clamp01(1f - (reloadEndTime - Time.time) / reloadDuration) : 0f;

        public event Action AmmoChanged;
        public event Action<bool> ReloadStateChanged;
        public event Action<bool> HeldStateChanged;

        XRGrabInteractable grab;
        IXRSelectInteractor holder;
        XRBaseControllerInteractor holderController;
        float nextFireTime;
        float reloadEndTime;
        float flashOffTime;
        float tracerOffTime;
        Collider lastLaserCollider;
        int lastLaserKind = -1;

        void Awake()
        {
            grab = GetComponent<XRGrabInteractable>();
            if (muzzle == null) muzzle = transform;
            if (reloadAction.bindings.Count == 0)
            {
                reloadAction.AddBinding("<XRController>/primaryButton");
                reloadAction.AddBinding("<XRController>/secondaryButton");
            }
            Ammo = magazineSize;
            if (muzzleFlash != null) muzzleFlash.SetActive(false);
            if (tracer != null) tracer.enabled = false;
            if (laserSight != null) laserSight.enabled = false;
            RefreshAmmoDisplay();
        }

        void OnEnable()
        {
            grab.activated.AddListener(OnActivated);
            grab.selectEntered.AddListener(OnSelectEntered);
            grab.selectExited.AddListener(OnSelectExited);
            reloadAction.performed += OnReloadPerformed;
            reloadAction.Enable();
        }

        void OnDisable()
        {
            grab.activated.RemoveListener(OnActivated);
            grab.selectEntered.RemoveListener(OnSelectEntered);
            grab.selectExited.RemoveListener(OnSelectExited);
            reloadAction.performed -= OnReloadPerformed;
            reloadAction.Disable();
        }

        void OnSelectEntered(SelectEnterEventArgs args)
        {
            holder = args.interactorObject;
            holderController = args.interactorObject as XRBaseControllerInteractor;
            HeldHand = ResolveHand(args.interactorObject.transform);
            if (laserSight != null) laserSight.enabled = true;
            HeldStateChanged?.Invoke(true);
        }

        void OnSelectExited(SelectExitEventArgs args)
        {
            if (args.interactorObject != holder) return;
            holder = null;
            holderController = null;
            HeldHand = Hand.None;
            if (laserSight != null) laserSight.enabled = false;
            HeldStateChanged?.Invoke(false);
        }

        void OnActivated(ActivateEventArgs args) => TryFire();

        void OnReloadPerformed(InputAction.CallbackContext ctx)
        {
            if (!IsHeld) return;
            // Dual wielding: a face button only reloads the blaster held in the same hand.
            Hand pressed = DeviceHand(ctx.control.device);
            if (pressed != Hand.None && HeldHand != Hand.None && pressed != HeldHand) return;
            StartReload();
        }

        static Hand DeviceHand(InputDevice device)
        {
            if (device == null) return Hand.None;
            foreach (var usage in device.usages)
            {
                if (usage == UnityEngine.InputSystem.CommonUsages.LeftHand) return Hand.Left;
                if (usage == UnityEngine.InputSystem.CommonUsages.RightHand) return Hand.Right;
            }
            return Hand.None;
        }

        /// <summary>Finds the hand from the rig hierarchy ("Left Controller" / "Right Controller").</summary>
        static Hand ResolveHand(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                string n = t.name;
                if (n.IndexOf("Left", StringComparison.OrdinalIgnoreCase) >= 0) return Hand.Left;
                if (n.IndexOf("Right", StringComparison.OrdinalIgnoreCase) >= 0) return Hand.Right;
            }
            return Hand.None;
        }

        /// <summary>Turns the Beat Rush unlimited-ammo rule on/off. Also cancels a reload and refills the magazine.</summary>
        public void SetUnlimitedAmmo(bool on)
        {
            if (UnlimitedAmmo == on) return;
            UnlimitedAmmo = on;
            ResetWeapon();
        }

        /// <summary>Restores a full magazine and cancels any reload (round start / restart).</summary>
        public void ResetWeapon()
        {
            IsReloading = false;
            Ammo = magazineSize;
            nextFireTime = 0f;
            AmmoChanged?.Invoke();
            ReloadStateChanged?.Invoke(false);
            RefreshAmmoDisplay();
        }

        public bool TryFire()
        {
            // Beat Rush: timestamp the shot first, at the moment the trigger fires (before raycast / hit handling).
            double shotSongTime = rhythmScoring != null ? rhythmScoring.CaptureShotTime() : double.NaN;
            var gm = GameManager.Instance;
            if (gm == null || !gm.IsPlaying) return false;
            if (!IsHeld || IsReloading || Time.time < nextFireTime) return false;

            if (Ammo <= 0)
            {
                nextFireTime = Time.time + 0.25f;
                if (audioManager != null) audioManager.Play(Sfx.DryFire, muzzle.position);
                return false;
            }

            nextFireTime = Time.time + fireCooldown;
            if (!UnlimitedAmmo) Ammo--;
            gm.Score.RegisterShot();

            Vector3 origin = muzzle.position;
            Vector3 dir = muzzle.forward;
            Vector3 end;

            if (Physics.Raycast(origin, dir, out RaycastHit hit, range, hitMask, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                Target target = hit.collider.GetComponentInParent<Target>();
                if (target != null && target.TryHit())
                {
                    int points = gm.Score.RegisterTargetHit(target, out int comboBonus);
                    int rhythmBonus = 0;
                    RhythmGrade grade = rhythmScoring != null
                        ? rhythmScoring.EvaluateHit(target, shotSongTime, out rhythmBonus)
                        : RhythmGrade.None;
                    if (effects != null) effects.PlayTargetHit(target, hit.point, points + rhythmBonus, comboBonus, grade);
                    if (audioManager != null) audioManager.PlayTargetHit(target, hit.point);
                }
                else
                {
                    gm.Score.RegisterMiss();
                    if (effects != null) effects.PlayImpact(hit.point, hit.normal);
                    if (audioManager != null) audioManager.Play(Sfx.Miss, hit.point, 0.6f);
                }
            }
            else
            {
                end = origin + dir * range;
                gm.Score.RegisterMiss();
            }

            ShowShotFeedback(origin, end);
            AmmoChanged?.Invoke();
            RefreshAmmoDisplay();
            return true;
        }

        public void StartReload()
        {
            if (UnlimitedAmmo || IsReloading || Ammo >= magazineSize) return;
            var gm = GameManager.Instance;
            if (gm == null || !gm.IsPlaying) return;

            IsReloading = true;
            reloadEndTime = Time.time + reloadDuration;
            if (audioManager != null) audioManager.Play(Sfx.Reload, transform.position);
            if (holderController != null) holderController.SendHapticImpulse(reloadHapticAmplitude, 0.08f);
            ReloadStateChanged?.Invoke(true);
            RefreshAmmoDisplay();
        }

        void Update()
        {
            float now = Time.time;

            if (IsReloading && now >= reloadEndTime)
            {
                IsReloading = false;
                Ammo = magazineSize;
                if (audioManager != null) audioManager.Play(Sfx.ReloadDone, transform.position);
                if (holderController != null) holderController.SendHapticImpulse(reloadHapticAmplitude, 0.05f);
                AmmoChanged?.Invoke();
                ReloadStateChanged?.Invoke(false);
                RefreshAmmoDisplay();
            }

            if (muzzleFlash != null && muzzleFlash.activeSelf && now >= flashOffTime) muzzleFlash.SetActive(false);
            if (tracer != null && tracer.enabled && now >= tracerOffTime) tracer.enabled = false;

            if (laserSight != null && laserSight.enabled) UpdateLaser();
        }

        void UpdateLaser()
        {
            Vector3 origin = muzzle.position;
            Vector3 dir = muzzle.forward;
            Vector3 end;
            Collider hitCol = null;
            if (Physics.Raycast(origin, dir, out RaycastHit hit, laserMaxLength, hitMask, QueryTriggerInteraction.Ignore))
            {
                end = hit.point;
                hitCol = hit.collider;
            }
            else end = origin + dir * laserMaxLength;

            laserSight.SetPosition(0, origin);
            laserSight.SetPosition(1, end);

            // Only look up the Target component when the collider under the laser changes.
            if (hitCol != lastLaserCollider)
            {
                lastLaserCollider = hitCol;
                int kind = 0;
                if (hitCol != null)
                {
                    var t = hitCol.GetComponentInParent<Target>();
                    if (t != null && t.IsActive) kind = t.IsPenalty ? 2 : 1;
                }
                if (kind != lastLaserKind)
                {
                    lastLaserKind = kind;
                    Color c = kind == 1 ? laserTargetColor : kind == 2 ? laserPenaltyColor : laserColor;
                    laserSight.startColor = c;
                    c.a = 0f;
                    laserSight.endColor = c;
                }
            }
        }

        void ShowShotFeedback(Vector3 origin, Vector3 end)
        {
            float now = Time.time;
            if (muzzleFlash != null)
            {
                muzzleFlash.SetActive(true);
                muzzleFlash.transform.localRotation = Quaternion.Euler(0f, 0f, UnityEngine.Random.Range(0f, 360f));
                flashOffTime = now + flashDuration;
            }
            if (tracer != null)
            {
                tracer.SetPosition(0, origin);
                tracer.SetPosition(1, end);
                tracer.enabled = true;
                tracerOffTime = now + tracerDuration;
            }
            if (audioManager != null) audioManager.Play(Sfx.Shoot, origin);
            if (holderController != null) holderController.SendHapticImpulse(fireHapticAmplitude, fireHapticDuration);
            lastLaserCollider = null; // force a laser colour refresh next frame
        }

        void RefreshAmmoDisplay()
        {
            if (ammoDisplay == null) return;
            if (UnlimitedAmmo)
            {
                ammoDisplay.SetText("INF");
                ammoDisplay.color = new Color(1f, 0.35f, 0.8f);
            }
            else if (IsReloading)
            {
                ammoDisplay.SetText("RLD");
                ammoDisplay.color = new Color(1f, 0.8f, 0.2f);
            }
            else
            {
                ammoDisplay.SetText("{0}", Ammo);
                ammoDisplay.color = Ammo == 0 ? new Color(1f, 0.25f, 0.25f) : Ammo <= 3 ? new Color(1f, 0.75f, 0.2f) : new Color(0.3f, 0.95f, 1f);
            }
        }
    }
}
