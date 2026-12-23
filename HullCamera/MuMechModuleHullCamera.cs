using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using KSP.Localization;

namespace HullcamVDS
{

    public class MuMechModuleHullCamera : PartModule
    {
        MovieTime mt = new MovieTime();

        // TODO: Bugs:
        // - If the vessel is entirely destroyed with AllowMainCamera == false it's still possible to get stuck without a camera.
        //   When that happens the menus don't work and we're stuck.
        //   The part might be dead but not removed, so part management needs improving.

        // TODO: If we prevent cycling between different vessels, then it's a better experience to keep track of each vessels active camera.
        // TODO: Test action groups.
        // TODO: Look at describing what camera we're viewing from.

        // TODO: No-main-camera issues:
        // - Can't rename vessel
        // - Can't make crew reports
        // - Can't control from different places

        private const bool adjustMode = false;

        [KSPField]
        public float cameraFoVMax = 60;

        [KSPField]
        public float cameraFoVMin = 60;

        [KSPField]
        public float cameraZoomMult = 1.25f;

        [KSPAction("#autoLOC_HULL_EVT_007")] //Zoom In
        public void ZoomInAction(KSPActionParam ap)
        {
            sActionFlags.zoomIn = true;
        }

        [KSPAction("#autoLOC_HULL_EVT_008")] //Zoom Out
        public void ZoomOutAction(KSPActionParam ap)
        {
            sActionFlags.zoomOut = true;
        }

        [KSPField]
        public Vector3 cameraPosition = Vector3.zero;

        [KSPField]
        public Vector3 cameraForward = Vector3.forward;

        [KSPField]
        public Vector3 cameraFlip = Vector3.forward;

        [KSPField]
        public Vector3 cameraUp = Vector3.up;

        [KSPField]
        public string cameraTransformName = "";

        [KSPField]
        public bool allowFlip = false;

        // Field of view to start with. When a part doesn't set this (0), it starts at cameraFoVMax.
        [KSPField]
        public float cameraFoV = 0;

        [KSPField(isPersistant = false)]
        public float cameraClip = 0.1f; //0.05f;

        [KSPField]
        public bool camActive = false; // Whether we're viewing from this camera. Only set this through SetCurrentCamera.

        [KSPField(isPersistant = true)]
        public bool camEnabled = true; // Lets us skip cycling through cameras.

        [KSPField(isPersistant = false)]
        public string cameraName = "Hull";

        [KSPField]
        public float cameraMode = 0;

        [KSPField(isPersistant = false)]
        public string mode = "Hull";

        public static List<MuMechModuleHullCamera> sCameras = new List<MuMechModuleHullCamera>();

        // Keep track of the camera we're viewing from.
        // A null value represents using the main camera.
        public static MuMechModuleHullCamera sCurrentCamera = null;

        // One camera module is the designated input handler, all others ignore it.
        // A camera's destroy function clears this and we have to set another in the update routine.
        public static MuMechModuleHullCamera sCurrentHandler = null;

        // Camera distance from active vessel
        public double sCameraDistance = double.NaN;

        // Takes a backup of the external camera.
        protected static Transform sOrigParent = null;
        protected static Quaternion sOrigRotation = Quaternion.identity;
        protected static Vector3 sOrigPosition = Vector3.zero;
        protected static float sOrigFov;
        protected static float sOrigClip;
        protected static Texture2D sOverlayTex = null;


        // Stores the intended action to allow it to be passed to the update function.
        // Is there a reason for the action being deferred until Update, or can they just call the same function?
        protected struct ActionFlags
        {
            public bool deactivateCamera;
            public bool nextCamera;
            public bool prevCamera;
            public bool zoomIn;
            public bool zoomOut;
        }
        protected static ActionFlags sActionFlags;

        #region Localization

        private static string locActivateCamera; //Activate Camera
        private static string locDeactivateCamera; //Deactivate Camera
        //private static string locNextCam; //Next Camera
        //private static string locPrevCam; //Previous Camera
        private static string locDisableCam; //Disable Camera
        private static string locEnableCam; //Enable Camera
        //private static string locZoomIn; //Zoom In
        //private static string locZoomOut; //Zoom Out

        private static string locOriginalControlPoint; //Original Control Point
        private static string locControlPointRestored; //Control Point restored to
        private static string locControlPointChanged; //Control Point changed to
        private static string locSwitchCamera; //Switching to camera
        private static string locVessel; //on vessel

        private static string locHintNext; //Next Camera
        private static string locHintPrev; //Previous Camera
        private static string locHintExit; //Exit Camera

        private static void LocalizationStringInit()
        {
            locActivateCamera = Localizer.Format("#autoLOC_HULL_EVT_001");
            locDeactivateCamera = Localizer.Format("#autoLOC_HULL_EVT_002");
            locEnableCam = Localizer.Format("#autoLOC_HULL_EVT_003");
            locDisableCam = Localizer.Format("#autoLOC_HULL_EVT_004");
            //locNextCam = Localizer.Format("#autoLOC_HULL_EVT_005");
            //locPrevCam = Localizer.Format("#autoLOC_HULL_EVT_006");
            //locZoomIn = Localizer.Format("#autoLOC_HULL_EVT_007");
            //locZoomOut = Localizer.Format("#autoLOC_HULL_EVT_008");

            locOriginalControlPoint = Localizer.Format("#autoLOC_HULL_MSG_001");
            locControlPointRestored = Localizer.Format("#autoLOC_HULL_MSG_002");
            locControlPointChanged = Localizer.Format("#autoLOC_HULL_MSG_003");
            locSwitchCamera = Localizer.Format("#autoLOC_HULL_MSG_004");
            locVessel = Localizer.Format("#autoLOC_HULL_MSG_005");

            locHintNext = Localizer.Format("#autoLOC_HULL_EVT_005");
            locHintPrev = Localizer.Format("#autoLOC_HULL_EVT_006");
            locHintExit = Localizer.Format("#autoLOC_HULL_MSG_006");
        }

        #endregion

        #region Configuration

        public static KeyBinding CAMERA_NEXT = new KeyBinding(KeyCode.O);
        public static KeyBinding CAMERA_PREV = new KeyBinding(KeyCode.P);
        public static KeyBinding CAMERA_RESET = new KeyBinding(KeyCode.Escape);

        // Allows switching to the main camera.
        // The main camera will only be used if there aren't any camera parts to use.
        public static bool sAllowMainCamera = true;

        // If the main camera can be switched to, allows cycling to it via next/previous actions.
        public static bool sCycleToMainCamera = true;

        // Prevents cycling to cameras not on the active vessel.
        public static bool sCycleOnlyActiveVessel = false;

        // Whether to log things to the debug log.
        // This could be made into an integer that describes how many things to log.
        public static bool sDebugOutput = false;

        public static bool sDisplayCameraNameWhenSwitching = true;
        public static bool sDisplayVesselNameWhenSwitching = true;
        public static float sMessageDuration = 3.0f;

        // Shows the keys to switch and exit after switching to a camera.
        public static bool sDisplayKeyHints = true;

        #endregion

        #region Static Initialization

        public static void DebugOutput(object o)
        {
            if (sDebugOutput)
            {
                Debug.Log("HullCam: " + o.ToString());
            }
        }

        //protected static bool sInit = false;

        protected static void StaticInit()
        {
            // Commented out so that we can reload the config by reloading a save file rather than restarting KSP.
            /*
			if (sInit)
			{
				return;
			}
			sInit = true;
			*/

            try
            {
                foreach (ConfigNode cfg in GameDatabase.Instance.GetConfigNodes("HullCameraVDSConfig"))
                {
                    if (cfg.HasNode("CAMERA_NEXT"))
                    {
                        CAMERA_NEXT.Load(cfg.GetNode("CAMERA_NEXT"));
                    }
                    if (cfg.HasNode("CAMERA_PREV"))
                    {
                        CAMERA_PREV.Load(cfg.GetNode("CAMERA_PREV"));
                    }
                    if (cfg.HasNode("CAMERA_RESET"))
                    {
                        CAMERA_RESET.Load(cfg.GetNode("CAMERA_RESET"));
                    }
                    if (cfg.HasValue("CycleMainCamera"))
                    {
                        sCycleToMainCamera = Boolean.Parse(cfg.GetValue("CycleMainCamera"));
                    }
                    if (cfg.HasValue("AllowMainCamera"))
                    {
                        sAllowMainCamera = Boolean.Parse(cfg.GetValue("AllowMainCamera"));
                    }
                    if (cfg.HasValue("CycleOnlyActiveVessel"))
                    {
                        sCycleOnlyActiveVessel = Boolean.Parse(cfg.GetValue("CycleOnlyActiveVessel"));
                    }
                    if (cfg.HasValue("DebugOutput"))
                    {
                        sDebugOutput = Boolean.Parse(cfg.GetValue("DebugOutput"));
                    }

                    if (cfg.HasValue("DisplayCameraNameWhenSwitching"))
                    {
                        sDisplayCameraNameWhenSwitching = Boolean.Parse(cfg.GetValue("DisplayCameraNameWhenSwitching"));
                    }
                    if (cfg.HasValue("DisplayVesselNameWhenSwitching"))
                    {
                        sDisplayVesselNameWhenSwitching = Boolean.Parse(cfg.GetValue("DisplayVesselNameWhenSwitching"));
                    }
                    if (cfg.HasValue("DisplayKeyHints"))
                    {
                        sDisplayKeyHints = Boolean.Parse(cfg.GetValue("DisplayKeyHints"));
                    }
                    if (cfg.HasValue("MessageDuration"))
                    {
                        try
                        {
                            sMessageDuration = (float)Double.Parse(cfg.GetValue("MessageDuration"));
                        }
                        catch { }
                        if (sMessageDuration < 1 || sMessageDuration > 10)
                            sMessageDuration = 3;
                    }
                }
            }
            catch (Exception e)
            {
                print("Exception when loading HullCamera config: " + e.ToString());
            }

            Debug.Log(string.Format("CMC: {0} AMC: {1} COA: {2}", sCycleToMainCamera, sAllowMainCamera, sCycleOnlyActiveVessel));
        }

        #endregion

        static Part sOrigVesselTransformPart;

        protected static void SaveMainCamera()
        {
            DebugOutput("SaveMainCamera");

            sOrigParent = FlightCamera.fetch.transform.parent;
            sOrigClip = Camera.main.nearClipPlane;
            sOrigFov = Camera.main.fieldOfView;
            sOrigPosition = FlightCamera.fetch.transform.localPosition;
            sOrigRotation = FlightCamera.fetch.transform.localRotation;
            SaveControlPoint();
        }

        // Remembers the part the active vessel is controlled from, so it can be restored later.
        private static void SaveControlPoint()
        {
            if (sOrigVesselTransformPart != null)
            {
                return;
            }

            sOrigVesselTransformPart = FlightGlobals.ActiveVessel.GetReferenceTransformPart();
            if (sOrigVesselTransformPart != null)
            {
                ScreenMessages.PostScreenMessage(locOriginalControlPoint + ": " + sOrigVesselTransformPart.partInfo.title);
            }
        }

        public static void RestoreMainFlightCamera(bool setFoV, bool setMode)
        {
            FlightCamera.fetch.transform.parent = sOrigParent;
            FlightCamera.fetch.transform.localPosition = sOrigPosition;
            FlightCamera.fetch.transform.localRotation = sOrigRotation;

            if (setFoV) {
                FlightCamera.fetch.SetFoV(sOrigFov);
            }

            if (setMode)
            {
                // setMode resets how far the view was moved with the middle mouse button, so put that back afterwards
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var offsetHdg = typeof(FlightCamera).GetField("offsetHdg", flags);
                var offsetPitch = typeof(FlightCamera).GetField("offsetPitch", flags);
                object origOffsetHdg = offsetHdg.GetValue(FlightCamera.fetch);
                object origOffsetPitch = offsetPitch.GetValue(FlightCamera.fetch);

                // Really just doing this for the camera mode message to show
                FlightCamera.fetch.setMode(FlightCamera.fetch.mode);

                offsetHdg.SetValue(FlightCamera.fetch, origOffsetHdg);
                offsetPitch.SetValue(FlightCamera.fetch, origOffsetPitch);

                // Set FoRlerp to startup value so zoom is smoother after setMode
                var flRef = typeof(FlightCamera).GetField("FoRlerp", flags);
                flRef.SetValue(FlightCamera.fetch, 1f);
            }

            Camera.main.nearClipPlane = sOrigClip;
        }
        protected static void RestoreMainCamera()
        {
            DebugOutput("RestoreMainCamera");

            if (sOrigParent)
            {
                FlightCamera.fetch.ActivateUpdate();
                // If FlightCamera is modified while in MapView game crashes
                // Ideally we RestoreMainFlightCamera before entering MapView but that requires a Harmony patch
                if (FlightCamera.fetch.enabled)
                {
                    DebugOutput("RestoreMainCamera: Calling RestoreMainFlightCamera");
                    RestoreMainFlightCamera(true, true);
                }
                else
                {
                    // Fix black screen when camera exploded, can alternatively use MapView.MapIsEnabled instead of try/catch but this is probably more robust
                    try
                    {
                        RestoreMainFlightCamera(false, false);
                    }
                    catch (NullReferenceException) { }

                    DebugOutput("RestoreMainCamera: FlightCamera will be restored on enable");
                }

                sOrigParent = null;
            }
            SetCurrentCamera(null);

            /////////////////////////////////////

            if (sOrigVesselTransformPart != null)
            {
                if (sOrigVesselTransformPart.vessel != FlightGlobals.ActiveVessel)
                {
                    // The part has ended up on another vessel (e.g. by undocking), so it's no use to this one.
                    sOrigVesselTransformPart = null;
                }
                else if (GameSettings.MODIFIER_KEY.GetKey(false))
                {
                    FlightGlobals.ActiveVessel.SetReferenceTransform(sOrigVesselTransformPart, true);
                    ScreenMessages.PostScreenMessage(locControlPointRestored + " " + sOrigVesselTransformPart.partInfo.title);
                    sOrigVesselTransformPart = null;
                }
            }
            /////////////////////////////////////


        }

        // The only place that changes which camera is being viewed from, so that there's never more than one active.
        // Pass null for the main camera. This doesn't move the flight camera, see RestoreMainCamera and UpdateCamera.
        private static void SetCurrentCamera(MuMechModuleHullCamera newCam)
        {
            MuMechModuleHullCamera oldCam = sCurrentCamera;

            // The old camera may already be destroyed, in which case Unity's == says it's null.
            if (!ReferenceEquals(oldCam, null))
            {
                oldCam.camActive = false;
                if (!ReferenceEquals(oldCam, newCam))
                {
                    oldCam.OnDeselected();
                }
            }

            sCurrentCamera = newCam;
            if (newCam != null)
            {
                newCam.camActive = true;
                newCam.UpdateActivateLabel();
            }
            if (oldCam != null && oldCam != newCam)
            {
                oldCam.UpdateActivateLabel();
            }

            changeCameraMode();
            UpdateKeyHints();
        }

        // Called when this is no longer the current camera. The part may already be destroyed.
        protected virtual void OnDeselected()
        {
        }

        private static ScreenMessage sKeyHints = null;

        // Shows the key hints for the current camera, in the same place as the ones for a Kerbal on EVA.
        private static void UpdateKeyHints()
        {
            HideKeyHints();

            // The keys only work in the flight view.
            if (!sDisplayKeyHints || sCurrentCamera == null || FlightGlobals.ActiveVessel == null ||
                CameraManager.Instance == null || CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.Flight)
            {
                return;
            }

            List<string> hints = new List<string>();
            // On EVA there's only the Kerbal's own view, which can always be left.
            bool isEVA = FlightGlobals.ActiveVessel.isEVA;
            if (!isEVA)
            {
                AddKeyHint(hints, CAMERA_NEXT, locHintNext);
                AddKeyHint(hints, CAMERA_PREV, locHintPrev);
            }
            if (sAllowMainCamera || isEVA)
            {
                AddKeyHint(hints, CAMERA_RESET, locHintExit);
            }

            if (hints.Count > 0)
            {
                sKeyHints = ScreenMessages.PostScreenMessage(String.Join("\n", hints.ToArray()), sMessageDuration, ScreenMessageStyle.KERBAL_EVA);
            }
        }

        private static void HideKeyHints()
        {
            if (sKeyHints != null && ScreenMessages.Instance != null && ScreenMessages.Instance.ActiveMessages.Contains(sKeyHints))
            {
                ScreenMessages.RemoveMessage(sKeyHints);
            }
            sKeyHints = null;
        }

        private static void AddKeyHint(List<string> hints, KeyBinding binding, string description)
        {
            KeyCodeExtended key = binding.primary.isNone ? binding.secondary : binding.primary;
            if (key.isNone)
            {
                return;
            }

            // KSP only has the names of these keys, but the symbols are what's on the keyboard.
            string keyName = key.ToString();
            if (key.code == KeyCode.Minus)
            {
                keyName = "-";
            }
            else if (key.code == KeyCode.Equals)
            {
                keyName = "=";
            }
            hints.Add("[" + keyName + "]: " + description);
        }

        private void UpdateActivateLabel()
        {
            Events["ActivateCamera"].guiName = camActive ? locDeactivateCamera : locActivateCamera;
        }

        // Applies the filter that belongs to the current camera, or none for the main camera.
        public static void changeCameraMode()
        {
            DebugOutput("changeCameraMode");

            CameraFilter.eCameraMode mode = CameraFilter.eCameraMode.Normal;
            if (sCurrentCamera != null && Enum.IsDefined(typeof(CameraFilter.eCameraMode), (int)sCurrentCamera.cameraMode))
            {
                mode = (CameraFilter.eCameraMode)(int)sCurrentCamera.cameraMode;
            }
            MovieTime.ApplyCameraMode(mode);
        }

        // Whether this camera can be switched to.
        private bool IsSelectable()
        {
            if (!camEnabled || part == null || part.State == PartStates.DEAD)
            {
                return false;
            }
            return !sCycleOnlyActiveVessel || FlightGlobals.ActiveVessel == null || FlightGlobals.ActiveVessel == vessel;
        }

        // Switches to the next (direction > 0) or previous (direction < 0) camera that can be used.
        protected static void CycleCamera(int direction)
        {
            DebugOutput(String.Format("CycleMainCamera({0})", direction));

            int step = direction < 0 ? -1 : 1;
            int count = sCameras.Count;

            // The main camera, if we can cycle to it, comes after the last camera.
            bool cycleToMain = sAllowMainCamera && sCycleToMainCamera;
            int slots = cycleToMain ? count + 1 : count;

            // From the main camera, next goes to the first camera and previous to the last.
            int start = sCameras.IndexOf(sCurrentCamera);
            if (start < 0)
            {
                start = step > 0 ? -1 : count;
            }

            for (int i = 1; i <= slots; i++)
            {
                int slot = (start + step * i) % slots;
                if (slot < 0)
                {
                    slot += slots;
                }
                if (slot == count)
                {
                    break; // Main camera
                }

                MuMechModuleHullCamera newCam = sCameras[slot];
                if (newCam == null || !newCam.IsSelectable())
                {
                    continue;
                }

                if (GameSettings.MODIFIER_KEY.GetKey(false))
                {
                    ControlFromCamera(newCam);
                }
                SetCurrentCamera(newCam);
                IdentifyCamera();
                return;
            }

            // Either it's the main camera's turn, or there's no camera to use and we default to main as a last-ditch effort.
            if (!ReferenceEquals(sCurrentCamera, null))
            {
                RestoreMainCamera();
            }
        }

        // If the camera is on a docking port of the active vessel, control the vessel from there.
        private static void ControlFromCamera(MuMechModuleHullCamera cam)
        {
            if (cam.vessel != FlightGlobals.ActiveVessel)
            {
                return;
            }

            ModuleDockingNode mdn = cam.part.FindModuleImplementing<ModuleDockingNode>();
            if (mdn != null)
            {
                SaveControlPoint();

                cam.part.SetReferenceTransform(mdn.controlTransform);
                FlightGlobals.ActiveVessel.SetReferenceTransform(cam.part, true);

                ScreenMessages.PostScreenMessage(locControlPointChanged + " " + cam.part.partInfo.title);
            }
        }

        static void IdentifyCamera()
        {
            if (sCurrentCamera != null && sDisplayCameraNameWhenSwitching)
            {
                if (sDisplayVesselNameWhenSwitching)
                    ScreenMessages.PostScreenMessage(locSwitchCamera + ": " + sCurrentCamera.cameraName + " " + locVessel + " " + sCurrentCamera.vessel.GetDisplayName(), sMessageDuration, ScreenMessageStyle.UPPER_CENTER);
                else
                    ScreenMessages.PostScreenMessage(locSwitchCamera + ": " + sCurrentCamera.cameraName, sMessageDuration, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        protected static void LeaveCamera()
        {
            DebugOutput("LeaveCamera");

            if (ReferenceEquals(sCurrentCamera, null))
            {
                return;
            }
            // The other cameras can't be used on EVA, so there we always go back to the main camera.
            if (sAllowMainCamera || (FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.isEVA))
            {
                RestoreMainCamera();
            }
            else
            {
                DebugOutput(" 5");
                CycleCamera(1);
            }
        }

        protected void Activate()
        {
            DebugOutput("Activate");

            if (part.State == PartStates.DEAD)
            {
                return;
            }
            if (camActive)
            {
                LeaveCamera();
                return;
            }

            SetCurrentCamera(this);
        }

        protected void DirtyWindow()
        {
            foreach (UIPartActionWindow w in GameObject.FindObjectsOfType(typeof(UIPartActionWindow)).Where(w => ((UIPartActionWindow)w).part == part))
            {
                w.displayDirty = true;
            }
        }

        #region Events

        // Note: Events show in the part menu in flight.

        [KSPEvent(guiActive = true, guiName = "#autoLOC_HULL_EVT_001")] //Activate Camera
        public void ActivateCamera()
        {
            Activate();
        }

        [KSPEvent(guiActive = true, guiName = "#autoLOC_HULL_EVT_004")] //Disable Camera
        public void EnableCamera()
        {
            if (part.State == PartStates.DEAD)
            {
                return;
            }

            camEnabled = !camEnabled;
            Events["EnableCamera"].guiName = camEnabled ? locDisableCam : locEnableCam;

            if (camActive && !camEnabled)
            {
                LeaveCamera();
            }

            DirtyWindow();
        }

        #endregion

        #region Actions

        // Note: Actions are available to action groups.

        [KSPAction("#autoLOC_HULL_EVT_001")] //Activate Camera
        public void ActivateCameraAction(KSPActionParam ap)
        {
            Activate();
        }

        [KSPAction("#autoLOC_HULL_EVT_002")] //Deactivate Camera
        public void DeactivateCameraAction(KSPActionParam ap)
        {
            if (part.State == PartStates.DEAD)
            {
                return;
            }

            if (camActive)
            {
                LeaveCamera();
            }
        }

        [KSPAction("#autoLOC_HULL_EVT_005")] //Next Camera
        public void NextCameraAction(KSPActionParam ap)
        {
            sActionFlags.nextCamera = true;
        }

        [KSPAction("#autoLOC_HULL_EVT_006")] //Previous Camera
        public void PreviousCameraAction(KSPActionParam ap)
        {
            sActionFlags.prevCamera = true;
        }

        #endregion

        #region Callbacks

        void DebugList()
        {

            foreach (PartModule s in sCameras)
            {
                Debug.Log(s);
            }

        }

        public void LateUpdate()
        {
            // In the VAB
            if (vessel == null)
            {
                return;
            }

            // MapView.MapIsEnabled was replaced by CameraManager.CameraMode.Flight

            if (sCurrentHandler == null || !sCurrentHandler.isActiveAndEnabled)
            {
                sCurrentHandler = this;
            }

            if (sCurrentHandler == this && sCurrentCamera != null)
            {
                if (sCurrentCamera.vessel != FlightGlobals.ActiveVessel && !sCurrentCamera.vessel.loaded)
                {
                    LeaveCamera();
                }
            }

            if (CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.Flight)
            {
                return;
            }

            // A Kerbal walks in the direction the camera is facing, so on EVA only its own view can be used, see EVACamera.
            if (FlightGlobals.ActiveVessel.isEVA)
            {
                if (sCurrentHandler == this)
                {
                    HandleEVAInput();
                }
                return;
            }

            if (sCurrentHandler == this)
            {
                HandleInput();
            }

            /*
	        if (sCurrentCamera == this)
			{
	            if (Input.GetKeyUp(KeyCode.Keypad8))
	            {
	                cameraPosition += cameraUp * 0.1f;
	            }
	            if (Input.GetKeyUp(KeyCode.Keypad2))
	            {
	                cameraPosition -= cameraUp * 0.1f;
	            }
	            if (Input.GetKeyUp(KeyCode.Keypad6))
	            {
	                cameraPosition += cameraForward * 0.1f;
	            }
	            if (Input.GetKeyUp(KeyCode.Keypad4))
	            {
	                cameraPosition -= cameraForward * 0.1f;
	            }
	            if (Input.GetKeyUp(KeyCode.Keypad7))
	            {
	                cameraClip += 0.05f;
	            }
	            if (Input.GetKeyUp(KeyCode.Keypad1))
	            {
	                cameraClip -= 0.05f;
	            }
	            if (Input.GetKeyUp(KeyCode.Keypad9))
	            {
	                cameraFoV += 5;
	            }
	            if (Input.GetKeyUp(KeyCode.Keypad3))
	            {
	                cameraFoV -= 5;
	            }
	            if (Input.GetKeyUp(KeyCode.KeypadMinus))
	            {
	                print("Position: " + cameraPosition + " - Clip = " + cameraClip + " - FoV = " + cameraFoV);
	            }
	        } */
            doOnUpdate();
        }

        // KSP and other mods lock the camera controls while typing in a dialog, for example. Action groups have their own lock.
        private static bool KeysLocked()
        {
            return InputLockManager.IsLocked(ControlTypes.CAMERACONTROLS);
        }

        // Only called for the designated input handler, so that each key press or action is handled once.
        private static void HandleInput()
        {
            bool useKeys = !KeysLocked();

            // Clear the flags first, so that an action isn't repeated every frame if something goes wrong.
            bool deactivate = sActionFlags.deactivateCamera || (useKeys && (CAMERA_RESET.GetKeyDown() || GameSettings.CAMERA_NEXT.GetKeyDown()));
            bool next = sActionFlags.nextCamera || (useKeys && CAMERA_NEXT.GetKeyDown());
            bool prev = sActionFlags.prevCamera || (useKeys && CAMERA_PREV.GetKeyDown());
            sActionFlags.deactivateCamera = false;
            sActionFlags.nextCamera = false;
            sActionFlags.prevCamera = false;

            if (deactivate)
            {
                LeaveCamera();
            }
            if (next)
            {
                CycleCamera(1);
            }
            if (prev)
            {
                CycleCamera(-1);
            }
        }

        private static void HandleEVAInput()
        {
            sActionFlags = new ActionFlags();

            if (!KeysLocked() && (CAMERA_RESET.GetKeyDown() || GameSettings.CAMERA_NEXT.GetKeyDown()))
            {
                LeaveCamera();
            }
        }

        //public override void OnUpdate()
        void doOnUpdate()
        {
            //base.OnUpdate();

            if (vessel == null)
            {
                return;
            }


            if (!camActive || CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.Flight)
                return;

            bool useKeys = !KeysLocked();
            if (sActionFlags.zoomIn || (useKeys && (GameSettings.ZOOM_IN.GetKeyDown() || Input.GetAxis("Mouse ScrollWheel") > 0)))
            {
                cameraFoV = Mathf.Clamp(cameraFoV / cameraZoomMult, cameraFoVMin, cameraFoVMax);
                sActionFlags.zoomIn = false;
            }
            if (sActionFlags.zoomOut || (useKeys && (GameSettings.ZOOM_OUT.GetKeyDown() || Input.GetAxis("Mouse ScrollWheel") < 0)))
            {
                cameraFoV = Mathf.Clamp(cameraFoV * cameraZoomMult, cameraFoVMin, cameraFoVMax);
                sActionFlags.zoomOut = false;
            }
            if (!FlightCamera.fetch.enabled)
            {
                cameraFoV = Mathf.Clamp(cameraFoV / cameraZoomMult, cameraFoVMin, cameraFoVMax);
            }
        }

        private void UpdateCamera()
        {
            // In the VAB
            if (vessel == null)
            {
                return;
            }

            // attempting to edit a disabled camera results in game glitching
            // on EVA the camera isn't attached to a part, see EVACamera
            if (!FlightCamera.fetch.enabled || FlightGlobals.ActiveVessel.isEVA)
            {
                return;
            }

            if (part.State == PartStates.DEAD)
            {
                if (camActive)
                {
                    LeaveCamera();
                }
                Events["ActivateCamera"].guiActive = false;
                Events["EnableCamera"].guiActive = false;
                camEnabled = false;
                camActive = false;
                DirtyWindow();
                CleanUp();
                return;
            }

            if (!sAllowMainCamera && sCurrentCamera == null && IsSelectable())
            {
                SetCurrentCamera(this);
            }

            if (!camActive)
            {
                return;
            }

            if (!camEnabled)
            {
                DebugOutput(" 3");
                CycleCamera(1);
                return;
            }

            // Either we haven't set sOriginParent, or we've nulled it when restoring the main camera, so we save it again here.
            if (sOrigParent == null)
            {
                SaveMainCamera();
            }

            FlightCamera.fetch.transform.parent = (cameraTransformName.Length > 0) ? part.FindModelTransform(cameraTransformName) : part.transform;
            FlightCamera.fetch.transform.localPosition = cameraPosition;
            FlightCamera.fetch.transform.localRotation = Quaternion.LookRotation(cameraForward, cameraUp);

            FlightCamera.fetch.DeactivateUpdate();
            FlightCamera.fetch.SetFoV(cameraFoV);
            Camera.main.nearClipPlane = cameraClip;

            // If we're only allowed to cycle the active vessel and viewing through a camera that's not the active vessel any more, then cycle to one that is.
            if (sCycleOnlyActiveVessel && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel != vessel)
            {
                DebugOutput(" 4");
                CycleCamera(1);
            }
        }

        public void FixedUpdate()
        {
            UpdateCamera();

            base.OnFixedUpdate();
        }

        private void onVesselSwitching(Vessel from, Vessel to)
        {
            // Leave the Kerbal's view before the flight camera moves to the other vessel.
            if (from != null && from.isEVA && !ReferenceEquals(sCurrentCamera, null))
            {
                RestoreMainCamera();
            }
        }

        private void onVesselChange(Vessel v)
        {
            // The saved control point belongs to the vessel we came from.
            if (sOrigVesselTransformPart != null && sOrigVesselTransformPart.vessel != v)
            {
                sOrigVesselTransformPart = null;
            }

            // We don't support viewing the cameras of a vessel while in EVA, restore to default one
            // If you want to view HullCam while in EVA consider using something like OCISLY
            if (v.isEVA && sCurrentCamera != null)
            {
                DebugOutput("Restoring EVA camera");
                RestoreMainCamera();
            }
        }

        void OnCameraChange(CameraManager.CameraMode m)
        {
            if (CameraManager.Instance == null)
                return;

            if (m != CameraManager.CameraMode.Flight)
            {
                HideKeyHints();
            }

            if (sCurrentCamera == null)
                return;

            if (m == CameraManager.CameraMode.IVA)
            {
                sCurrentCamera.mt.SetCameraMode(CameraFilter.eCameraMode.Normal);
            } 
            else if (m == CameraManager.CameraMode.Flight)
            {
                changeCameraMode();
            }
        }

        private void onGameSceneLoadRequested(GameScenes gameScene)
        {
            if (sCurrentCamera != null)
            {
                DebugOutput("Clearing camera list");
                sCameras.Clear();
                sCurrentCamera.mt.SetCameraMode(CameraFilter.eCameraMode.Normal);
                sCurrentCamera = null;
            }
        }

        public override void OnStart(StartState state)
        {
            LocalizationStringInit();
            StaticInit();

            GameEvents.onGameSceneLoadRequested.Add(onGameSceneLoadRequested);
            GameEvents.onVesselSwitching.Add(onVesselSwitching);
            GameEvents.onVesselChange.Add(onVesselChange);
            GameEvents.OnCameraChange.Add(OnCameraChange);

            // We restore camera back to default before entering MapView, this prevents flicker from that
            MapView.OnExitMapView += UpdateCamera;

            // Reading camEnabled right away, so is something setting this value?
            // KSPFields are saving game state.
            // So this must also be called when we load the game too.
            if ((state != StartState.None) && (state != StartState.Editor))
            {
                if (!sCameras.Contains(this))
                {
                    sCameras.Add(this);
                    this.cameraFoV = this.cameraFoV > 0 ? Mathf.Clamp(this.cameraFoV, this.cameraFoVMin, this.cameraFoVMax) : this.cameraFoVMax;
                    DebugOutput(String.Format("Added, now {0}", sCameras.Count));
                }
                CleanUpWithVessel();
            }
            part.OnJustAboutToBeDestroyed += CleanUp;
            part.OnEditorDestroy += CleanUp;

            if (part.State == PartStates.DEAD)
            {
                Events["ActivateCamera"].guiActive = false;
                Events["EnableCamera"].guiActive = false;
            }
            else
            {
                Events["EnableCamera"].guiName = camEnabled ? locDisableCam : locEnableCam;
            }

            base.OnStart(state);
        }

        private void CleanUpWithVessel()
        {
            Vessel current = vessel;
            current.OnJustAboutToBeDestroyed += () =>
            {
                // When docking or sitting down in a command chair, only the vessel goes away and the part moves to the other one.
                if (part != null && vessel != null && vessel != current)
                {
                    CleanUpWithVessel();
                }
                else
                {
                    CleanUp();
                }
            };
        }

        public void CleanUp()
        {
            DebugOutput("Cleanup");
            if (sCurrentHandler == this)
            {
                DebugOutput("sCurrentHandler is this");
                sCurrentHandler = null;
            }

            // Take it off the list first, so that we can't switch back to it.
            bool wasCurrent = ReferenceEquals(sCurrentCamera, this);
            bool removed = sCameras.Remove(this);
            if (removed)
            {
                DebugOutput(String.Format("Removed, now {0}", sCameras.Count));
            }

            // On destruction, always revert to the main camera so that the flight camera isn't destroyed along with the part.
            // If the main camera isn't allowed, UpdateCamera of a remaining camera takes over from there.
            if (wasCurrent || (removed && sCameras.Count < 1 && sOrigParent != null))
            {
                RestoreMainCamera();
            }
        }

        public void onVesselDestroy()
        {
            if (sCameras.Contains(this))
            {
                DebugOutput("onVesselDestroy");
                sCameras.Remove(this);
                DebugOutput(String.Format("Removed, now {0}", sCameras.Count));
                LeaveCamera();
            }
        }

        public virtual void OnDestroy()
        {
            GameEvents.onGameSceneLoadRequested.Remove(onGameSceneLoadRequested);
            GameEvents.onVesselSwitching.Remove(onVesselSwitching);
            GameEvents.onVesselChange.Remove(onVesselChange);
            GameEvents.OnCameraChange.Remove(OnCameraChange);

            MapView.OnExitMapView -= UpdateCamera;

            DebugOutput("OnDestroy");
            CleanUp();
        }

        private void Remove()
        {
            DebugOutput("On Unload");
            LeaveCamera();
        }



        #endregion
    }

}