using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;

///Incorporates code from The HullCameraZoom class of Albert VDS's Mechjeb hullcam fork
///(See http://forum.kerbalspaceprogram.com/threads/46365-0-23-Hullcam-VDS-Added-new-cameras-by-Rubber-Ducky-Updated-30-Dec)
///And design recommended by a question on the unity forums answered by skovacs1 
///(See http://answers.unity3d.com/questions/25965/camera-orbit-on-mouse-drag.html)
namespace HullcamVDS {

public class EVACamera : MuMechModuleHullCamera
    {        
    [KSPField]
    new public float cameraFoVMax = 60;
    
    [KSPField]
    new public float cameraFoVMin = 60;
    
    [KSPField]
    new public float cameraZoomMult = 1.1f;
            
    private bool resetting = false; //The green dude is in the act of facing forward again
    private float resetTimer = 0.0F; //Our countdown for the motion of looking forward again
    private float resetTime = 0.25F; //How long to take to reset
    private float lookSpeed = 10.0F; //Sensitivity to mouse movement
    
    private Vector3 eyeOffset = Vector3.forward * 0.1F; //Eyes don't exist at a point when you move your head
    private Vector3 headLocation = Vector3.up * .35f; // Where the centre of the head is
    
    private float Latitude = 0.0F;
    private float Azimuth = 0.0F;
    
    private float maxLatitude = 38.0F; // Don't allow further motion that this (degrees)
    private float maxAzimuth = 60.0F;
     
    private float endLatitude = 0.0F; //the angles we've reached upon letting go of the mouse
    private float endAzimuth = 0.0F; 
    
    private Quaternion rotation;
    private bool init = false; //Because I wanted code to run on construction, but couldn't figure it out.
    
    public override void OnUpdate()
    {
        base.OnUpdate();
        
        ///THIS IS A HACK
        if (!init) {
            cameraPosition = headLocation + eyeOffset;
            cameraClip = 0.08f;
            init = true;
        }
        //I got lazy. I'm sure there's a better way to do this, but I wasn't sure how exactly a constructor would be 
        //called when adding the module to the part (i.e. the Kerbal).
        ///END HACK
        
        if (vessel == null)
        {
            return;
        }

        // The rest is for a Kerbal in a command chair. On EVA the flight camera does the looking around.
        if (vessel.isEVA)
        {
            return;
        }

        if (!camActive || CameraManager.Instance.currentCameraMode != CameraManager.CameraMode.Flight)
            return;
       
        if (GameSettings.ZOOM_IN.GetKeyDown() || (Input.GetAxis("Mouse ScrollWheel") > 0))
        {
            cameraFoV = Mathf.Clamp(cameraFoV / cameraZoomMult, cameraFoVMin, cameraFoVMax);
        }
        if (GameSettings.ZOOM_OUT.GetKeyDown() || (Input.GetAxis("Mouse ScrollWheel") < 0))
        {
            cameraFoV = Mathf.Clamp(cameraFoV * cameraZoomMult, cameraFoVMin, cameraFoVMax);
        }
        if (MapView.MapIsEnabled) 
        { 
            cameraFoV = Mathf.Clamp (cameraFoV / cameraZoomMult, cameraFoVMin, cameraFoVMax);
        }
        
        ///NEW STUFF HERE:
        if(!resetting && Input.GetMouseButtonUp(1)) { //Released right mouse button
         resetting = true; 
         endLatitude = Latitude; //the angles we've reached upon letting go of the mouse
         endAzimuth = Azimuth;
         resetTimer = resetTime; //Reset the reset timer (count down)
         resetting = true;
        }
        if(!resetting && Input.GetMouseButton(1)) { // Right Mouse Button Down
            //Change the angles by the mouse movement
            Azimuth += Input.GetAxis("Mouse X") * lookSpeed;
            Latitude += Input.GetAxis("Mouse Y") * lookSpeed;
            if (Mathf.Abs(Azimuth) > maxAzimuth) {
                Azimuth = maxAzimuth * Mathf.Sign(Azimuth);
            }
            if (Mathf.Abs(Latitude) > maxLatitude) {
                Latitude = maxLatitude * Mathf.Sign(Latitude);
            }
            Reorient();
        } //button held down
        if(resetting && !Input.GetMouseButton(1)) { //Reset
            resetTimer -= Time.deltaTime; //keep counting down;
            if (resetTimer <= 0.0F) { // don't allow negative timer values
                resetTimer = 0.0F;
                resetting = false;
            }
            var amountReset = resetTimer / resetTime; //How far we are in the reset
            Latitude = Mathf.LerpAngle(0.0F, endLatitude, amountReset); //Interpolate
            Azimuth = Mathf.LerpAngle(0.0F, endAzimuth, amountReset);
            Reorient();
        }
    }
    
    private void Reorient() {
        //Euler angle rotation of our up and forward camera vectors
        rotation = Quaternion.Euler(0.0F, Azimuth, 0.0F) * Quaternion.Euler(-Latitude, 0.0F, 0.0F);
        cameraForward = rotation * Vector3.forward;
        cameraUp = rotation * Vector3.up;
        cameraPosition = headLocation + rotation * eyeOffset;
    }

    #region View on EVA

    // KSP steers a Kerbal on EVA by the direction of the flight camera. If the camera turned along with the Kerbal, they
    // would keep turning each other. So on EVA the flight camera isn't attached to the Kerbal: KSP keeps controlling its
    // direction, and we only move it to the Kerbal's head, after KSP has updated it and until just before the next update.

    private const float evaMinPitch = -1.4F; // How far to look up (radians)
    private const float evaNearClip = 0.08F;
    private const float evaEyeDrop = 0.05F; // How far the eyes are below the center of the head
    private const float headSmoothing = 12.0F; // Dampens the movement of the head while walking

    // Parts of the head that aren't attached to the helmet.
    private static readonly string[] headMeshNames = { "head", "eye", "pupil", "teeth", "tongue", "helmet", "visor", "kerbalgirl_mesh", "hair" };

    private bool addedCallbacks = false;
    private bool viewing = false; // Whether we've changed the settings of the flight camera
    private bool faceForward = true; // Not when returning from the map
    private bool cameraMoved = false;
    private Vector3 stockPosition; // Where KSP put the flight camera, relative to its pivot
    private Vector3 smoothHead; // Relative to the part
    private KerbalEVA kerbal;

    private float savedMinPitch;
    private float savedMinDistance;
    private float savedMaxDistance;
    private float savedMinHeightAtMinDist;
    private float savedMinHeightAtMaxDist;
    private float savedNearClip;

    private readonly List<Renderer> headRenderers = new List<Renderer>();
    private readonly List<UnityEngine.Rendering.ShadowCastingMode> savedShadowModes = new List<UnityEngine.Rendering.ShadowCastingMode>();
    private bool headHidden = false;

    public override void OnStart(StartState state)
    {
        base.OnStart(state);

        if (HighLogic.LoadedSceneIsFlight && !addedCallbacks)
        {
            addedCallbacks = true;
            TimingManager.LateUpdateAdd(TimingManager.TimingStage.ObscenelyEarly, BeforeFlightCamera);
            // The flight camera is updated after TimingStage.Late, so that would be too early.
            TimingManager.LateUpdateAdd(TimingManager.TimingStage.BetterLateThanNever, AfterFlightCamera);
        }
    }

    public override void OnDestroy()
    {
        if (addedCallbacks)
        {
            addedCallbacks = false;
            TimingManager.LateUpdateRemove(TimingManager.TimingStage.ObscenelyEarly, BeforeFlightCamera);
            TimingManager.LateUpdateRemove(TimingManager.TimingStage.BetterLateThanNever, AfterFlightCamera);
        }
        EndView();

        base.OnDestroy();
    }

    protected override void OnDeselected()
    {
        faceForward = true;
        EndView();
    }

    private bool CanView()
    {
        return camActive && part != null && vessel != null && vessel.isEVA && vessel == FlightGlobals.ActiveVessel &&
            CameraManager.Instance != null && CameraManager.Instance.currentCameraMode == CameraManager.CameraMode.Flight &&
            FlightCamera.fetch != null && FlightCamera.fetch.enabled && FlightCamera.fetch.updateActive;
    }

    // Puts the flight camera back where KSP left it, since KSP continues from there.
    private void BeforeFlightCamera()
    {
        if (cameraMoved)
        {
            cameraMoved = false;
            if (FlightCamera.fetch != null)
            {
                FlightCamera.fetch.transform.localPosition = stockPosition;
            }
        }
    }

    private void AfterFlightCamera()
    {
        if (camActive && !camEnabled && vessel != null && vessel.isEVA)
        {
            LeaveCamera();
            return;
        }

        if (!CanView())
        {
            EndView();
            return;
        }
        if (!viewing)
        {
            BeginView();
        }

        Transform cam = FlightCamera.fetch.transform;
        stockPosition = cam.localPosition;
        cameraMoved = true;

        smoothHead = Vector3.Lerp(smoothHead, GetHeadPosition(), headSmoothing * Time.deltaTime);
        cam.position = part.transform.TransformPoint(smoothHead) + cam.forward * eyeOffset.magnitude;
        FlightCamera.fetch.mainCamera.nearClipPlane = evaNearClip;
    }

    private void BeginView()
    {
        DebugOutput("BeginView");

        FlightCamera cam = FlightCamera.fetch;
        viewing = true;
        kerbal = part.FindModuleImplementing<KerbalEVA>();
        smoothHead = GetHeadPosition();

        savedMinPitch = cam.minPitch;
        savedMinDistance = cam.minDistance;
        savedMaxDistance = cam.maxDistance;
        savedMinHeightAtMinDist = cam.minHeightAtMinDist;
        savedMinHeightAtMaxDist = cam.minHeightAtMaxDist;
        savedNearClip = cam.mainCamera.nearClipPlane;

        // Keep the distance, so that it's still the same when we leave.
        cam.minDistance = cam.maxDistance = cam.Distance;

        // KSP doesn't let the camera look up when that would put it below the ground, but we're not at that position.
        cam.minPitch = evaMinPitch;
        cam.minHeightAtMinDist = cam.minHeightAtMaxDist = -1000000.0F;

        // Start by looking the way the Kerbal is facing.
        if (faceForward)
        {
            cam.SetCamCoordsFromPosition(cam.GetPivot().position - part.transform.forward * cam.Distance);
            faceForward = false;
        }

        FindHeadRenderers();
        Camera.onPreCull += HideHead;
        Camera.onPostRender += ShowHead;
    }

    // Can be called at any time, also when the Kerbal is already destroyed.
    private void EndView()
    {
        if (!viewing)
        {
            return;
        }
        DebugOutput("EndView");
        viewing = false;

        Camera.onPreCull -= HideHead;
        Camera.onPostRender -= ShowHead;
        RestoreHead();
        headRenderers.Clear();
        kerbal = null;

        BeforeFlightCamera();

        FlightCamera cam = FlightCamera.fetch;
        if (cam != null)
        {
            cam.minPitch = savedMinPitch;
            cam.minDistance = savedMinDistance;
            cam.maxDistance = savedMaxDistance;
            cam.minHeightAtMinDist = savedMinHeightAtMinDist;
            cam.minHeightAtMaxDist = savedMinHeightAtMaxDist;
            if (cam.mainCamera != null)
            {
                cam.mainCamera.nearClipPlane = savedNearClip;
            }
        }
    }

    // The height of the eyes in the center of the head, relative to the part and following the animations.
    private Vector3 GetHeadPosition()
    {
        if (kerbal != null && kerbal.helmetCollider != null)
        {
            SphereCollider head = kerbal.helmetCollider;
            return part.transform.InverseTransformPoint(head.transform.TransformPoint(head.center)) - Vector3.up * evaEyeDrop;
        }
        return headLocation;
    }

    private void FindHeadRenderers()
    {
        headRenderers.Clear();
        foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
        {
            bool isHead = false;
            if (r is MeshRenderer || r is SkinnedMeshRenderer)
            {
                string meshName = r.name.ToLowerInvariant();
                isHead = headMeshNames.Any(n => meshName.Contains(n));
                if (kerbal != null)
                {
                    isHead |= r == kerbal.helmetMesh || r == kerbal.VisorRenderer ||
                        (kerbal.helmetTransform != null && r.transform.IsChildOf(kerbal.helmetTransform));
                    isHead &= r != kerbal.bodyMesh && r != kerbal.neckringMesh;
                }
            }

            DebugOutput((isHead ? "Head: " : "Not head: ") + r.name);
            if (isHead)
            {
                headRenderers.Add(r);
            }
        }
    }

    // The head is only hidden while the flight camera renders, so it's still there for its shadow and for other cameras,
    // such as the Kerbal's portrait.
    private void HideHead(Camera cam)
    {
        if (headHidden || FlightCamera.fetch == null || cam != FlightCamera.fetch.mainCamera)
        {
            return;
        }

        headHidden = true;
        savedShadowModes.Clear();
        foreach (Renderer r in headRenderers)
        {
            savedShadowModes.Add(r != null ? r.shadowCastingMode : UnityEngine.Rendering.ShadowCastingMode.On);
            if (r != null)
            {
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
            }
        }
    }

    private void ShowHead(Camera cam)
    {
        if (FlightCamera.fetch != null && cam == FlightCamera.fetch.mainCamera)
        {
            RestoreHead();
        }
    }

    private void RestoreHead()
    {
        if (!headHidden)
        {
            return;
        }

        headHidden = false;
        for (int i = 0; i < headRenderers.Count; i++)
        {
            if (headRenderers[i] != null)
            {
                headRenderers[i].shadowCastingMode = savedShadowModes[i];
            }
        }
    }

    #endregion
}

#if false
    //Add EVA camera to all Kerbals on EVA
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
public class initKerbalEVA : UnityEngine.MonoBehaviour {
	public void Awake() {
           
		ConfigNode EVA = new ConfigNode("MODULE");
		EVA.AddValue("name", "EVACamera");
		EVA.AddValue("cameraName", "EVACam");

		try {
						
			PartLoader.getPartInfoByName("kerbalEVA").partPrefab.AddModule(EVA);
		}
		catch{}

		try { PartLoader.getPartInfoByName("kerbalEVAfemale").partPrefab.AddModule(EVA); 
		}
		catch {}
            try
            {

                PartLoader.getPartInfoByName("kerbalEVAVintage").partPrefab.AddModule(EVA);
            }
            catch { }

            try
            {
                PartLoader.getPartInfoByName("kerbalEVAfemaleVintage").partPrefab.AddModule(EVA);
            }
            catch { }


        }
    }
#endif

}