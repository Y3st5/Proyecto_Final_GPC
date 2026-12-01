using System;
using UnityEngine;

/// <summary>
/// Cámara cinematográfica del menú de inicio.
///
/// Mantiene una órbita infinita alrededor de la villa mientras el menú está
/// abierto. Al pulsar Jugar, la cámara vuela suavemente desde la órbita hasta
/// la vista exacta del jugador, de modo que la partida empieza sin saltos.
///
/// Flujo:
///   Despegando  -> la cámara sale de la vista del jugador y se va a la órbita.
///   Orbitando   -> gira indefinidamente hasta que el menú pide aterrizar.
///   Aterrizando -> vuelve a la vista del jugador y avisa con un callback.
///
/// Lo controla <see cref="MainMenuController"/>. Si no se añade en el
/// Inspector, el menú lo crea automáticamente en su mismo GameObject.
/// </summary>
[DisallowMultipleComponent]
public class CinematicaInicio : MonoBehaviour
{
    public enum Estado
    {
        Inactiva,
        Despegando,
        Orbitando,
        Aterrizando
    }

    [Header("Órbita")]
    [Tooltip("Centro alrededor del cual gira la cámara (coordenadas de mundo).")]
    [SerializeField] private Vector3 centro = new Vector3(0f, 2f, 0f);
    [Tooltip("Radio de la órbita en metros.")]
    [SerializeField, Min(1f)] private float radio = 34f;
    [Tooltip("Altura de la cámara (coordenadas de mundo).")]
    [SerializeField] private float altura = 16f;
    [Tooltip("Segundos que tarda en dar una vuelta completa.")]
    [SerializeField, Min(2f)] private float duracionVuelta = 45f;
    [Tooltip("Invierte el sentido de giro.")]
    [SerializeField] private bool sentidoHorario = false;
    [Tooltip("Oscilación vertical suave para que la órbita no sea mecánica (metros).")]
    [SerializeField, Min(0f)] private float oscilacionAltura = 1.5f;
    [Tooltip("Velocidad de la oscilación vertical (radianes/segundo).")]
    [SerializeField, Min(0f)] private float velocidadOscilacion = 0.22f;

    [Header("Transiciones")]
    [Tooltip("Segundos que tarda la cámara en salir de la vista del jugador hacia la órbita.")]
    [SerializeField, Min(0f)] private float duracionDespegue = 2f;
    [Tooltip("Segundos que tarda la cámara en aterrizar en la vista del jugador al pulsar Jugar.")]
    [SerializeField, Min(0.1f)] private float duracionAterrizaje = 1.8f;
    [Tooltip("Pausa el ciclo día/noche mientras la cinemática está activa.")]
    [SerializeField] private bool pausarCicloDiaNoche = true;

    [Header("Cámara")]
    [Tooltip("Si se deja vacío se usa Camera.main.")]
    [SerializeField] private Camera camara;
    [Tooltip("Grados extra de FOV durante la órbita (vista más amplia).")]
    [SerializeField, Range(0f, 30f)] private float fovExtra = 6f;

    /// <summary>Estado actual de la cinemática.</summary>
    public Estado EstadoActual { get; private set; } = Estado.Inactiva;

    /// <summary>True mientras la cámara está siendo controlada por la cinemática.</summary>
    public bool EstaActiva => EstadoActual != Estado.Inactiva;

    /// <summary>True si hay una cámara disponible para animar.</summary>
    public bool PuedeReproducir => ObtenerCamara() != null;

    private PlayerCameraFollow follow;
    private bool followEstabaActivo;

    // Vista de juego a la que hay que volver al aterrizar.
    private Vector3 posicionFinal;
    private Quaternion rotacionFinal;
    private float fovFinal;

    private CicloDiaNoche ciclo;
    private bool cicloEstabaPausado;

    // Despegue.
    private Vector3 despeguePosicion;
    private Quaternion despegueRotacion;
    private float despegueFov;
    private float tiempoDespegue;

    // Órbita.
    private float anguloBase;
    private float tiempoOrbita;

    // Aterrizaje.
    private Vector3 aterrizajePosicion;
    private Quaternion aterrizajeRotacion;
    private float aterrizajeFov;
    private float tiempoAterrizaje;
    private Action alTerminar;

    private Camera ObtenerCamara()
    {
        if (camara == null) camara = Camera.main;
        return camara;
    }

    /// <summary>
    /// Empieza (o retoma) la órbita infinita. Captura la vista actual de la
    /// cámara como destino del futuro aterrizaje.
    /// </summary>
    public void IniciarOrbita()
    {
        if (EstadoActual == Estado.Despegando || EstadoActual == Estado.Orbitando)
            return;

        Camera cam = ObtenerCamara();
        if (cam == null)
            return;

        // Si venimos de una órbita/aterrizaje anterior, la pose final capturada
        // sigue siendo válida; solo se recaptura al arrancar de cero.
        if (EstadoActual == Estado.Inactiva)
        {
            posicionFinal = cam.transform.position;
            rotacionFinal = cam.transform.rotation;
            fovFinal = cam.fieldOfView;

            follow = cam.GetComponent<PlayerCameraFollow>();
            followEstabaActivo = follow != null && follow.enabled;
            if (follow != null)
                follow.enabled = false;

            if (pausarCicloDiaNoche)
            {
                ciclo = FindFirstObjectByType<CicloDiaNoche>();
                if (ciclo != null)
                {
                    cicloEstabaPausado = ciclo.pausar;
                    ciclo.pausar = true;
                }
            }
        }

        Vector3 plano = cam.transform.position - centro;
        anguloBase = Mathf.Atan2(plano.z, plano.x);

        despeguePosicion = cam.transform.position;
        despegueRotacion = cam.transform.rotation;
        despegueFov = cam.fieldOfView;
        tiempoDespegue = Time.unscaledTime;

        tiempoOrbita = 0f;
        alTerminar = null;

        EstadoActual = duracionDespegue > 0.01f ? Estado.Despegando : Estado.Orbitando;

        if (EstadoActual == Estado.Orbitando)
            AplicarPoseOrbita(anguloBase);
    }

    /// <summary>
    /// Abandona la órbita y vuela hasta la vista del jugador. El callback se
    /// invoca al terminar (o de inmediato si no había cinemática activa).
    /// </summary>
    public void Aterrizar(Action alTerminar)
    {
        if (EstadoActual == Estado.Inactiva)
        {
            alTerminar?.Invoke();
            return;
        }

        this.alTerminar = alTerminar;

        if (EstadoActual == Estado.Aterrizando)
            return;

        Camera cam = ObtenerCamara();
        if (cam == null)
        {
            Finalizar();
            return;
        }

        aterrizajePosicion = cam.transform.position;
        aterrizajeRotacion = cam.transform.rotation;
        aterrizajeFov = cam.fieldOfView;
        tiempoAterrizaje = Time.unscaledTime;

        EstadoActual = Estado.Aterrizando;
    }

    /// <summary>Cancela la cinemática y devuelve la cámara a su vista de juego.</summary>
    public void Detener()
    {
        if (EstadoActual == Estado.Inactiva)
            return;

        EstadoActual = Estado.Aterrizando;
        aterrizajePosicion = posicionFinal;
        aterrizajeRotacion = rotacionFinal;
        aterrizajeFov = fovFinal;
        tiempoAterrizaje = Time.unscaledTime - duracionAterrizaje;
    }

    private void LateUpdate()
    {
        switch (EstadoActual)
        {
            case Estado.Despegando:
                ActualizarDespegue();
                break;

            case Estado.Orbitando:
                tiempoOrbita += Time.unscaledDeltaTime;
                float direccion = sentidoHorario ? -1f : 1f;
                float angulo = anguloBase +
                               direccion * (tiempoOrbita / duracionVuelta) * Mathf.PI * 2f;
                AplicarPoseOrbita(angulo);
                break;

            case Estado.Aterrizando:
                ActualizarAterrizaje();
                break;
        }
    }

    private void ActualizarDespegue()
    {
        Camera cam = ObtenerCamara();
        if (cam == null)
        {
            Finalizar();
            return;
        }

        float t = Mathf.Clamp01((Time.unscaledTime - tiempoDespegue) / duracionDespegue);
        float suave = t * t * (3f - 2f * t);

        Vector3 posOrbita = CalcularPosicionOrbita(anguloBase);
        Quaternion rotOrbita = CalcularRotacionOrbita(posOrbita);

        cam.transform.SetPositionAndRotation(
            Vector3.Lerp(despeguePosicion, posOrbita, suave),
            Quaternion.Slerp(despegueRotacion, rotOrbita, suave));
        cam.fieldOfView = Mathf.Lerp(despegueFov, fovFinal + fovExtra, suave);

        if (t >= 1f)
        {
            EstadoActual = Estado.Orbitando;
            tiempoOrbita = 0f;
        }
    }

    private void ActualizarAterrizaje()
    {
        Camera cam = ObtenerCamara();
        if (cam == null)
        {
            Finalizar();
            return;
        }

        float t = Mathf.Clamp01((Time.unscaledTime - tiempoAterrizaje) / duracionAterrizaje);
        float suave = t * t * (3f - 2f * t);

        cam.transform.SetPositionAndRotation(
            Vector3.Lerp(aterrizajePosicion, posicionFinal, suave),
            Quaternion.Slerp(aterrizajeRotacion, rotacionFinal, suave));
        cam.fieldOfView = Mathf.Lerp(aterrizajeFov, fovFinal, suave);

        if (t >= 1f)
            Finalizar();
    }

    private void AplicarPoseOrbita(float angulo)
    {
        Camera cam = ObtenerCamara();
        if (cam == null)
            return;

        Vector3 pos = CalcularPosicionOrbita(angulo);
        cam.transform.SetPositionAndRotation(pos, CalcularRotacionOrbita(pos));
        cam.fieldOfView = fovFinal + fovExtra;
    }

    private Vector3 CalcularPosicionOrbita(float angulo)
    {
        float bob = oscilacionAltura * Mathf.Sin(tiempoOrbita * velocidadOscilacion);
        return new Vector3(
            centro.x + Mathf.Cos(angulo) * radio,
            altura + bob,
            centro.z + Mathf.Sin(angulo) * radio);
    }

    private Quaternion CalcularRotacionOrbita(Vector3 posicion)
    {
        Vector3 mirada = centro - posicion;
        return mirada.sqrMagnitude > 0.0001f
            ? Quaternion.LookRotation(mirada.normalized, Vector3.up)
            : rotacionFinal;
    }

    private void Finalizar()
    {
        bool estabaActiva = EstadoActual != Estado.Inactiva;
        EstadoActual = Estado.Inactiva;

        if (estabaActiva)
        {
            Camera cam = ObtenerCamara();
            if (cam != null)
            {
                cam.transform.SetPositionAndRotation(posicionFinal, rotacionFinal);
                cam.fieldOfView = fovFinal;
            }
        }

        RestaurarDependencias();

        Action callback = alTerminar;
        alTerminar = null;
        callback?.Invoke();
    }

    private void RestaurarDependencias()
    {
        if (follow != null)
        {
            follow.enabled = followEstabaActivo;
            follow = null;
        }

        if (ciclo != null)
        {
            ciclo.pausar = cicloEstabaPausado;
            ciclo = null;
        }
    }

    private void OnDisable()
    {
        // Si la escena se descarga o se desactiva el menú a mitad de la órbita,
        // devolver cámara y tiempo a su estado normal.
        if (EstadoActual == Estado.Inactiva)
            return;

        EstadoActual = Estado.Inactiva;

        if (camara != null)
        {
            camara.transform.SetPositionAndRotation(posicionFinal, rotacionFinal);
            camara.fieldOfView = fovFinal;
        }

        RestaurarDependencias();
        alTerminar = null;
    }
}
