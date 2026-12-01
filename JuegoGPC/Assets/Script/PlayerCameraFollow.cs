using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Serialization;

/// <summary>
/// Cámara en tercera persona que sigue al Player y orbita con la acción "Look"
/// del Action Map "Player" (ratón / stick derecho).
///
/// Con la tecla "1" alterna suavemente entre tercera persona y primera persona
/// (estilo GTA V): se interpola la posición desde el offset de tercera persona
/// hasta los ojos del personaje, manteniendo yaw/pitch y ocultando su malla
/// cuando la cámara ya está dentro del modelo.
///
/// Resolución del input (segura, sin depender del Inspector):
///   1) Asset asignado en el Inspector (inputActionsAsset).
///   2) Resources.Load("InputSystem_Actions").
///   3) Clase generada InputSystem_Actions (JSON embebido). Siempre disponible.
/// </summary>
[RequireComponent(typeof(Camera))]
[DisallowMultipleComponent]
public class PlayerCameraFollow : MonoBehaviour
{
    [Header("Referencias")]
    [Tooltip("Transform a seguir. Si es null se busca un GameObject con tag 'Player'.")]
    [SerializeField] private Transform playerTarget;
    [Tooltip("Opcional. Asset de acciones (InputSystem_Actions). Si queda vacío se resuelve automáticamente.")]
    [SerializeField] private InputActionAsset inputActionsAsset;
    [Tooltip("Opcional. Raíz del modelo a ocultar en 1ra persona. Si es null se buscan renderers bajo el Player.")]
    [SerializeField] private Transform playerModelRoot;
    [Tooltip("Opcional. Renderers del personaje. Si está vacío se detectan automáticamente.")]
    [SerializeField] private Renderer[] playerRenderers;
    [Tooltip("Opcional. MainMenuController para impedir el cambio con el menú abierto. Se detecta automáticamente.")]
    [SerializeField] private MainMenuController mainMenuController;

    [Header("Órbita")]
    [Tooltip("Distancia de la cámara en tercera persona.")]
    [SerializeField, FormerlySerializedAs("distance"), Min(0.5f)] private float thirdPersonDistance = 4.5f;
    [Tooltip("Offset del pivote de tercera persona respecto al Player. Y = altura; X/Z se rotan con el Player.")]
    [SerializeField] private Vector3 thirdPersonOffset = new Vector3(0f, 1.6f, 0f);
    [SerializeField, Min(0.01f)] private float mouseSensitivity = 0.12f;
    [SerializeField] private bool invertY = false;
    [SerializeField] private float pitchMin = -35f;
    [SerializeField] private float pitchMax = 70f;

    [Header("Primera persona")]
    [Tooltip("Duración de la transición entre 3ra y 1ra persona (segundos).")]
    [SerializeField, Min(0.01f)] private float transitionDuration = 0.35f;
    [Tooltip("Posición de los ojos respecto al Player. Y es altura en mundo; X/Z se rotan con el Player.")]
    [SerializeField] private Vector3 firstPersonOffset = new Vector3(0f, 1.65f, 0.1f);
    [Tooltip("Oculta los Renderers del personaje al llegar a primera persona.")]
    [SerializeField] private bool hidePlayerMeshInFirstPerson = true;

    [Header("Colisión")]
    [SerializeField, Min(0.01f)] private float collisionRadius = 0.3f;
    [SerializeField, Min(0.1f)] private float minDistance = 0.6f;
    [SerializeField] private LayerMask collisionMask = ~0;

    [Header("Suavizado")]
    [SerializeField, Min(0.001f)] private float positionSmoothTime = 0.06f;
    [SerializeField, Min(0.001f)] private float rotationSmoothTime = 0.05f;

    [Header("Cursor")]
    [SerializeField] private bool lockCursorOnStart = true;

    // --- Estado ---
    private InputAction lookAction;
    private InputSystem_Actions generatedActions;
    private float yaw;
    private float pitch;
    private float currentDistance;
    private Vector3 positionVelocity;

    // 0 = tercera persona, 1 = primera persona.
    private float transitionT;
    private float targetTransitionT;
    private bool isFirstPerson;
    private bool meshHidden;

    private const string PlayerMapName = "Player";
    private const string LookActionName = "Look";
    private const float MeshHideThreshold = 0.9f;

    private void Awake()
    {
        if (playerTarget == null)
        {
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) playerTarget = go.transform;
            else Debug.LogWarning("[PlayerCameraFollow] No se encontró 'Player'. Asígnalo en el Inspector.");
        }

        if (mainMenuController == null)
            mainMenuController = FindFirstObjectByType<MainMenuController>();

        CachePlayerRenderers();

        InputActionAsset asset = ResolveAsset();
        if (asset != null)
        {
            InputActionMap map = asset.FindActionMap(PlayerMapName, throwIfNotFound: false);
            if (map != null) lookAction = map.FindAction(LookActionName, throwIfNotFound: false);
        }

        // Estado inicial: mirando al player desde atrás.
        Vector3 e = transform.eulerAngles;
        yaw = e.y;
        pitch = NormalizePitch(e.x);
        currentDistance = thirdPersonDistance;
        transitionT = 0f;
        targetTransitionT = 0f;
        isFirstPerson = false;

        if (playerTarget != null)
            SnapBehindPlayer();

        ApplyPlayerMeshVisibility(false);
    }

    private InputActionAsset ResolveAsset()
    {
        if (inputActionsAsset != null) return inputActionsAsset;

        InputActionAsset fromResources = Resources.Load<InputActionAsset>("InputSystem_Actions");
        if (fromResources != null) return fromResources;

        generatedActions = new InputSystem_Actions();
        return generatedActions.asset;
    }

    private void CachePlayerRenderers()
    {
        if (playerRenderers != null && playerRenderers.Length > 0)
            return;

        Transform root = playerModelRoot != null ? playerModelRoot : playerTarget;
        if (root == null)
            return;

        Renderer[] found = root.GetComponentsInChildren<Renderer>(true);
        if (found == null || found.Length == 0)
            return;

        playerRenderers = found;
    }

    private void OnEnable()
    {
        EnableLook(true);
        if (lockCursorOnStart) SetCursorLock(true);
    }

    private void OnDisable()
    {
        EnableLook(false);
        SetCursorLock(false);

        // Si el menú desactiva la cámara mientras estábamos en 1ra persona,
        // el personaje debe volver a ser visible al regresar al juego.
        ApplyPlayerMeshVisibility(false);
    }

    private void OnDestroy()
    {
        generatedActions?.Dispose();
        generatedActions = null;
    }

    private void EnableLook(bool enable)
    {
        if (lookAction != null)
        {
            if (enable) lookAction.Enable(); else lookAction.Disable();
        }
        else if (generatedActions != null)
        {
            if (enable) generatedActions.Player.Enable(); else generatedActions.Player.Disable();
        }
    }

    private void Update()
    {
        if (!CanToggleCameraMode())
            return;

        bool pressed;
#if ENABLE_INPUT_SYSTEM
        pressed = Keyboard.current != null && Keyboard.current.digit1Key.wasPressedThisFrame;
#else
        pressed = Input.GetKeyDown(KeyCode.Alpha1);
#endif
        if (pressed)
            ToggleCameraMode();
    }

    private bool CanToggleCameraMode()
    {
        if (playerTarget == null || !playerTarget.gameObject.activeInHierarchy)
            return false;

        // Menú visible => cursor desbloqueado y controles desactivados.
        if (Cursor.lockState != CursorLockMode.Locked)
            return false;

        return mainMenuController == null || !mainMenuController.IsMenuOpen;
    }

    /// <summary>Alterna entre tercera y primera persona.</summary>
    public void ToggleCameraMode()
    {
        SetFirstPerson(!isFirstPerson);
    }

    /// <summary>Fuerza un modo de cámara. La transición sigue siendo suave.</summary>
    public void SetFirstPerson(bool firstPerson)
    {
        if (isFirstPerson == firstPerson)
            return;

        isFirstPerson = firstPerson;
        targetTransitionT = firstPerson ? 1f : 0f;

        // Al volver a tercera persona, devolver la malla de inmediato.
        if (!firstPerson)
            ApplyPlayerMeshVisibility(false);
    }

    private void LateUpdate()
    {
        if (playerTarget == null || lookAction == null)
            return;

        ReadLook();
        UpdateTransition();
        UpdatePosition();
        UpdateRotation();
        UpdatePlayerMeshVisibility();
    }

    private void ReadLook()
    {
        Vector2 look = lookAction.ReadValue<Vector2>();
        yaw += look.x * mouseSensitivity;
        pitch += (invertY ? look.y : -look.y) * mouseSensitivity;
        pitch = Mathf.Clamp(pitch, pitchMin, pitchMax);
    }

    private void UpdateTransition()
    {
        if (Mathf.Approximately(transitionT, targetTransitionT))
            return;

        float step = Time.deltaTime / Mathf.Max(0.01f, transitionDuration);
        transitionT = Mathf.MoveTowards(transitionT, targetTransitionT, step);
    }

    private void UpdatePosition()
    {
        Quaternion orbit = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 thirdPersonPivot = GetThirdPersonPivot();
        Vector3 back = orbit * Vector3.back;

        float desired = thirdPersonDistance;
        if (Physics.SphereCast(thirdPersonPivot, collisionRadius, back, out RaycastHit hit, thirdPersonDistance, collisionMask, QueryTriggerInteraction.Ignore))
            desired = Mathf.Max(minDistance, hit.distance - collisionRadius);

        // Alejar suavemente, acercar rápido (evita atravesar paredes).
        currentDistance = Mathf.Lerp(currentDistance, desired, desired < currentDistance ? 0.9f : 0.12f);

        Vector3 thirdPersonPos = thirdPersonPivot + back * currentDistance;
        Vector3 firstPersonPos = GetFirstPersonEyePosition();

        // Curva suave (smoothstep) para evitar aceleraciones bruscas al inicio/final.
        float t = transitionT * transitionT * (3f - 2f * transitionT);
        Vector3 targetPos = Vector3.Lerp(thirdPersonPos, firstPersonPos, t);

        transform.position = Vector3.SmoothDamp(transform.position, targetPos, ref positionVelocity, positionSmoothTime);
    }

    private void UpdateRotation()
    {
        // La rotación depende solo de yaw/pitch, que no se modifican durante
        // la transición: el jugador sigue mirando exactamente al mismo punto.
        Quaternion orbit = Quaternion.Euler(pitch, yaw, 0f);
        Quaternion targetRot = Quaternion.LookRotation(orbit * Vector3.forward, Vector3.up);

        // Slerp con factor independiente del framerate.
        float t = 1f - Mathf.Exp(-Time.deltaTime / Mathf.Max(0.0001f, rotationSmoothTime));
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, t);
    }

    private void UpdatePlayerMeshVisibility()
    {
        bool shouldHide = isFirstPerson && transitionT >= MeshHideThreshold;
        ApplyPlayerMeshVisibility(shouldHide);
    }

    private void ApplyPlayerMeshVisibility(bool hide)
    {
        if (!hidePlayerMeshInFirstPerson)
            hide = false;

        if (meshHidden == hide)
            return;

        if (playerRenderers == null)
            return;

        for (int i = 0; i < playerRenderers.Length; i++)
        {
            if (playerRenderers[i] != null)
                playerRenderers[i].enabled = !hide;
        }

        meshHidden = hide;
    }

    private Vector3 GetThirdPersonPivot()
    {
        return playerTarget.position + RotateYawOffset(thirdPersonOffset);
    }

    private Vector3 GetFirstPersonEyePosition()
    {
        return playerTarget.position + RotateYawOffset(firstPersonOffset);
    }

    /// <summary>Rota X/Z con la orientación del Player; Y se usa como altura en mundo.</summary>
    private Vector3 RotateYawOffset(Vector3 offset)
    {
        Quaternion playerYaw = Quaternion.Euler(0f, playerTarget.eulerAngles.y, 0f);
        Vector3 horizontal = new Vector3(offset.x, 0f, offset.z);
        return Vector3.up * offset.y + playerYaw * horizontal;
    }

    /// <summary>Coloca la cámara detrás del player mirando en la dirección en que mira.</summary>
    private void SnapBehindPlayer()
    {
        Vector3 pivot = GetThirdPersonPivot();
        Quaternion orbit = Quaternion.Euler(pitch, yaw, 0f);
        transform.position = pivot + orbit * Vector3.back * thirdPersonDistance;
        transform.rotation = Quaternion.LookRotation(orbit * Vector3.forward, Vector3.up);
        currentDistance = thirdPersonDistance;
        positionVelocity = Vector3.zero;
        transitionT = 0f;
        targetTransitionT = 0f;
    }

    private static float NormalizePitch(float x) => x > 180f ? x - 360f : x;

    public void SetCursorLock(bool locked)
    {
        Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !locked;
    }

    public void AdjustDistance(float delta)
    {
        thirdPersonDistance = Mathf.Clamp(thirdPersonDistance + delta, minDistance, 20f);
    }

    // --- API pública ---
    public Transform PlayerTarget => playerTarget;
    public float CurrentYaw => yaw;
    public float CurrentPitch => pitch;
    public bool IsFirstPerson => isFirstPerson;
    public float TransitionProgress => transitionT;
}
