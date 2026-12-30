using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Oxide.Core;
using Oxide.Core.Plugins;
using Oxide.Game.Rust.Cui;
using UnityEngine;

namespace Oxide.Plugins
{
    [Info("Arena", "SCR98", "2.5.9")]
    [Description("Arena de NPC con aspecto de jugador que corren y esquivan obstáculos. Todo se controla desde un panel.")]
    class Arena : RustPlugin
    {
        #region Constantes

        private const string PermAdmin = "arena.admin";
        private const string UiFondo = "Arena.Fondo";
        private const string UiContenido = "Arena.Contenido";
        private const string UiCardEstado = "Arena.CardEstado";
        private const string UiVivos = "Arena.Vivos";
        private const string UiMarcador = "Arena.Marcador";
        private const string UiVida = "Arena.Vida";
        private const string UiCapaCajas = "Arena.CapaCajas"; // capa vacia bajo el contenido del panel: aqui van los cuadros mientras el panel esta abierto
        private const string Prefijo = "<color=#f78a1f>[Arena]</color> ";

        // Prefab de jugador normal: el NPC se ve como un personaje, no como un científico
        // (mismo prefab que usa MyNPC: NPCPlayer con modelo de jugador)
        private const string PrefabMini = "assets/content/vehicles/minicopter/minicopter.entity.prefab";
        private const string PrefabJugador = "assets/prefabs/player/player.prefab";

        private const string FuenteNormal = "robotocondensed-regular.ttf";
        private const string FuenteNegrita = "robotocondensed-bold.ttf";

        // Paleta: tema claro y naranja (igual que ElTiempo)
        private const string ColFondo = "0.10 0.07 0.04 0.55";
        private const string ColPanel = "0.992 0.972 0.945 1";
        private const string ColTarjeta = "1 1 1 1";
        private const string ColNaranja = "0.97 0.52 0.12 1";
        private const string ColNaranjaOsc = "0.78 0.36 0.04 1";
        private const string ColNaranjaClaro = "1 0.925 0.83 1";
        private const string ColTexto = "0.22 0.18 0.15 1";
        private const string ColSuave = "0.55 0.48 0.42 1";
        private const string ColApagado = "0.94 0.92 0.90 1";
        private const string ColBlanco = "1 1 1 1";
        private const string ColNegro = "0 0 0 1";
        private const string ColBlancoSuave = "1 1 1 0.85";

        // Salud de los bots
        private const string ColVidaCritica = "0.90 0.12 0.12 1";   // Rojo     0-20%
        private const string ColVidaBaja = "1.00 0.45 0.05 1";      // Naranja  21-40%
        private const string ColVidaMedia = "1.00 0.82 0.05 1";     // Amarillo 41-60%
        private const string ColVidaBuena = "0.55 0.78 0.20 1";     // Verde claro 61-80%
        private const string ColVidaAlta = "0.10 0.80 0.30 1";      // Verde    81-100% (o mas)

        // Movimiento de los NPC
        private const float Gravedad = 20f;   // saltos secos, no flotando
        private const float ImpulsoSalto = 7.5f;   // solo de reserva: el salto real se calcula segun la altura
        private const float AlturaMaxSalto = 1.5f; // obstaculos mas altos se rodean (los mas bajos se saltan o escalan)
        private const float AlturaMini = 35f;      // altura de vuelo sobre el terreno

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static readonly float[] AngulosEsquivar = { 35f, 70f, 110f, 150f };
        private static readonly float[] AngulosVuelo = { 40f, 80f, 120f };

        #endregion

        #region Configuracion y datos

        private class PluginConfig
        {
            public int CantQuietos = 25;          // se quedan parados
            public int CantCorriendo = 25;        // corren por su zona
            public int CantCaminando = 0;         // caminan por su zona
            public int CantMinis = 2;             // minihelicopteros con 1 persona (solo piloto)
            public int CantMinisDobles = 1;       // minihelicopteros con 2 personas (piloto y pasajero)
            public float Radius = 200f;
            public int Rings = 10;                // anillos de reparto (10 = cada 10% del radio)
            public float RespawnSeconds = 5f;
            public bool InfinitePlayerAmmo = true;
            public bool NoWeaponWear = true;
            public bool PlayerImmortal = true;    // tu: no recibes dano ni te baja hambre/sed
            public bool BotsImmortal = false;     // los bots no reciben dano
            public float RunSpeed = 5.5f;
            public float WalkSpeed = 2.8f;
            public float MiniSpeed = 18f;
            public float MinSpawnDistance = 25f;   // distancia minima a los jugadores al aparecer (m)
            public bool RoamFullArena = true;      // true: recorren toda la arena; false: solo su zona
            public bool MiniMotorEncendido = true; // helices girando en los minihelicopteros
            public bool SpawnVisible = false;      // los NPC aparecen donde tu puedas verlos (y ellos a ti)
            public bool ShowHitDistance = true;    // marcador con la distancia al NPC al que aciertas
            public int HitCorner = 1;              // 0 arriba izq. | 1 arriba der. | 2 abajo der. | 3 abajo izq.
            public int HitSlot = 0;                // 0 = en la esquina | 1 = al lado (hacia dentro en horizontal) | 2 = debajo/encima (hacia dentro en vertical)
            public bool ShowHealth = false;        // cuadro con la vida del NPC al que aciertas
            public int HealthCorner = 1;           // igual que HitCorner
            public int HealthSlot = 2;             // igual que HitSlot (por defecto: debajo del de distancia)
            public bool HealthColorBackground = false; // false: el TEXTO cambia de color (fondo blanco) | true: cambia el FONDO y el texto es siempre blanco
            public bool RemoveAnimals = true;      // elimina los animales que haya dentro de la arena (mientras esta activa)
            public int ConfigVersion = 0;          // para migrar ajustes de versiones anteriores
        }

        private class OutfitSet
        {
            public string Name;
            public List<ItemData> Items = new List<ItemData>();
        }

        private class ItemData
        {
            public string ShortName;
            public ulong Skin;
            public int Amount;
            public string Container;
            public int Slot;
        }

        private PluginConfig config;

        private readonly Dictionary<string, OutfitSet> outfits =
            new Dictionary<string, OutfitSet>(StringComparer.OrdinalIgnoreCase);

        protected override void LoadDefaultConfig()
        {
            config = new PluginConfig { ConfigVersion = 4 };
            SaveConfig();
        }

        protected override void LoadConfig()
        {
            base.LoadConfig();

            try
            {
                config = Config.ReadObject<PluginConfig>();
                if (config == null) throw new Exception();

                // Migracion: municion infinita, sin desgaste e inmortal pasan a estar activados por defecto
                if (config.ConfigVersion < 2)
                {
                    config.InfinitePlayerAmmo = true;
                    config.NoWeaponWear = true;
                    config.PlayerImmortal = true;
                    config.ConfigVersion = 2;
                    SaveConfig();
                }

                // Migracion: se aplican una sola vez los nuevos valores por defecto
                if (config.ConfigVersion < 3)
                {
                    config.CantQuietos = 25;
                    config.CantCorriendo = 25;
                    config.CantCaminando = 0;
                    config.CantMinis = 3;
                    config.Radius = 200f;
                    config.MinSpawnDistance = 25f;
                    config.Rings = 10;
                    config.RespawnSeconds = 5f;
                    config.InfinitePlayerAmmo = true;
                    config.NoWeaponWear = true;
                    config.PlayerImmortal = true;
                    config.BotsImmortal = false;
                    config.SpawnVisible = false;
                    config.ShowHitDistance = true;
                    config.HitCorner = 1; // arriba a la derecha
                    config.ConfigVersion = 3;
                    SaveConfig();
                }

                // Migracion: minihelicopteros de 1 persona (2) y de 2 personas (1)
                if (config.ConfigVersion < 4)
                {
                    config.CantMinis = 2;
                    config.CantMinisDobles = 1;
                    config.ConfigVersion = 4;
                    SaveConfig();
                }

                NormalizarCajas();
            }
            catch
            {
                PrintWarning("Configuración no válida. Se creará una nueva.");
                LoadDefaultConfig();
            }
        }

        protected override void SaveConfig()
        {
            Config.WriteObject(config, true);
        }

        private void LoadOutfits()
        {
            outfits.Clear();

            string archivo = Name + "_Outfits";

            // Migracion: si no hay datos nuevos, se usan los del plugin antiguo
            if (!Interface.Oxide.DataFileSystem.ExistsDatafile(archivo) &&
                Interface.Oxide.DataFileSystem.ExistsDatafile("RandomNPCArena_Outfits"))
            {
                archivo = "RandomNPCArena_Outfits";
            }

            Dictionary<string, OutfitSet> stored;
            try { stored = Interface.Oxide.DataFileSystem.ReadObject<Dictionary<string, OutfitSet>>(archivo); }
            catch { stored = null; }

            if (stored == null) return;

            foreach (var entry in stored)
            {
                if (entry.Value != null) outfits[entry.Key] = entry.Value;
            }

            if (archivo != Name + "_Outfits") SaveOutfits();
        }

        private void SaveOutfits()
        {
            Interface.Oxide.DataFileSystem.WriteObject(Name + "_Outfits", outfits);
        }

        #endregion

        #region Estado de la arena

        private enum TipoBot { Quieto, Correr, Caminar, Mini, MiniDoble }

        private static readonly TipoBot[] TodosLosTipos =
            { TipoBot.Quieto, TipoBot.Correr, TipoBot.Caminar, TipoBot.Mini, TipoBot.MiniDoble };

        private class Bot
        {
            public TipoBot Tipo;
            public bool Roto;             // dio un error al moverse: se retira
            public Rigidbody Cuerpo;      // fisicas del mini (se mantienen desactivadas)
            public BaseVehicle Mini;      // solo para los pilotos
            public BasePlayer Npc;
            public Vector3 Meta;
            public bool TieneMeta;
            public float MetaHasta;
            public float Lado = 1f;       // hacia que lado prefiere rodear
            public float VelY;
            public bool EnAire;
            public float SaltoEspera;
            public float Atasco;
            public Vector3 Mira = Vector3.forward;
            public float SondeoEspera;    // los sondeos de obstaculos no se hacen en cada tick
            public Vector3 DirEsq = Vector3.forward;
            public bool SaltoEsq;
            public float EsquivarHasta;   // mantiene un rodeo un momento para no zigzaguear
            public int Slot;              // hueco de la arena (decide su anillo y su sector)
            public Vector3 Home;          // donde aparecio: patrulla por esa zona
            public int Lod = 1;           // 1 = cada frame; mas alto = piensa menos veces (lejos de los jugadores)
            public float AcumDt;
            public float UltimoMov;       // ultimo paso de movimiento (cada NPC piensa a su ritmo)
            public float UltimaRed;
            public float UltimaCompleta;
            public float UltimaMotor;
            public Vector3 PosGrupo;
            // Vuelo del mini
            public float Giro;            // rumbo en grados
            public float VelGiro;         // grados por segundo
            public float Vel;             // velocidad hacia delante
            public float VelV;            // velocidad vertical
            public float Cabeceo;
            public float Alabeo;
            public float AltVuelo = 35f;  // altura sobre el terreno que prefiere este piloto
            public float AltObjetivo;
            public float Desvio;          // giro extra para esquivar
            public float DesvioHasta;
            public bool Frenar;
            public float AltoSalto = 1f;  // altura del obstaculo que va a saltar
            public Vector3 VelH;          // velocidad horizontal real (con inercia: derrapa un poco al girar)
            public float AltSuave;        // altura objetivo suavizada (no salta de golpe)
            public float Fase;            // desfase propio para el balanceo de cada piloto
            public BasePlayer Pasajero;   // solo en MiniDoble: segunda persona del mini
        }

        private class Pendiente
        {
            public TipoBot Tipo;
            public int Slot;
            public float Hora;
            public int Fallos;            // intentos sin sitio visible (tras varios se relaja la condicion)
        }

        private readonly List<Bot> bots = new List<Bot>();
        private readonly HashSet<BasePlayer> botNpcs = new HashSet<BasePlayer>();
        private readonly Dictionary<BaseEntity, Bot> minis = new Dictionary<BaseEntity, Bot>();
        private readonly List<Pendiente> pendientes = new List<Pendiente>(); // huecos que toca volver a rellenar

        private bool arenaActiva;
        private ulong idJugadorArena;     // quien inicio la arena: los NPC quietos lo miran a el
        private int erroresMini;
        private bool errorMostrado;
        private Vector3 centro;
        private Timer arenaTimer;
        private float ultimoTick;
        private int contadorTick;
        private readonly List<KeyValuePair<Vector3, float>> muertes = new List<KeyValuePair<Vector3, float>>();
        private int contadorNpc;
        private ulong idUnico;

        private int maskObstaculos;
        private int maskSuelo;
        private int maskVuelo;
        private int maskArboles;

        // Colecciones reutilizadas para no generar basura en cada tick
        private readonly HashSet<int> ocupadosCache = new HashSet<int>();
        private readonly List<Vector3> posJugadores = new List<Vector3>(); // posiciones de los jugadores (se leen una vez por calculo de LOD)

        // Interfaz
        private readonly HashSet<ulong> abiertos = new HashSet<ulong>();
        private readonly Dictionary<ulong, string> ultimoVivos = new Dictionary<ulong, string>();
        private Timer tickUi;

        #endregion

        #region Hooks

        private void Init()
        {
            permission.RegisterPermission(PermAdmin, this);
            LoadOutfits();

            maskObstaculos = LayerMask.GetMask("World", "Construction", "Deployed", "Tree",
                "Vehicle Detailed", "Vehicle Large");
            maskSuelo = LayerMask.GetMask("Terrain", "World", "Construction");
            // Obstaculos para el helicoptero (sin vehiculos, para no chocar con el propio mini)
            maskVuelo = LayerMask.GetMask("Terrain", "World", "Construction", "Deployed", "Tree");            // Solo troncos de arbol (las hojas no tienen colision en el servidor)
            maskArboles = LayerMask.GetMask("Tree");
        }

        private void OnServerInitialized()
        {
            LimpiarRestos();
            timer.Every(1f, MantenerJugadores);

            // Limpia munición oculta que hubiera quedado guardada de un cierre anterior
            foreach (BasePlayer p in BasePlayer.activePlayerList) QuitarMunicionOculta(p);
            foreach (BasePlayer p in BasePlayer.sleepingPlayerList) QuitarMunicionOculta(p);

            // Detecta las armas arrojadas y las repone
            timer.Every(0.1f, () =>
            {
                foreach (BasePlayer p in BasePlayer.activePlayerList) VigilarArmas(p);
            });

            // Repone la munición oculta según el arma en la mano y la retira cuando ya no toca
            timer.Every(1f, () =>
            {
                foreach (BasePlayer p in BasePlayer.activePlayerList) SincronizarMunicion(p);
            });

            // Lista de animales del mapa (una sola busqueda; despues se mantiene con OnEntitySpawned)
            EscanearAnimales();
        }

        // Modo inmortal del jugador: vida, comida y agua siempre al maximo (solo con la arena activa)
        private void MantenerJugadores()
        {
            if (!arenaActiva || !config.PlayerImmortal) return;

            foreach (BasePlayer p in BasePlayer.activePlayerList)
            {
                if (p == null || !p.IsConnected || p.IsDead() || botNpcs.Contains(p) || !TienePermiso(p)) continue;

                PlayerMetabolism m = p.metabolism;
                if (m != null)
                {
                    m.calories.value = m.calories.max;
                    m.hydration.value = m.hydration.max;
                }

                if (p.health < p.MaxHealth()) p.SetHealth(p.MaxHealth());
            }
        }

        private void Unload()
        {
            DetenerArena();
            LimpiarRestos();

            foreach (var jugador in BasePlayer.activePlayerList)
            {
                QuitarMunicionOculta(jugador);
                RestaurarLanzables(jugador);
                CuiHelper.DestroyUi(jugador, UiFondo);
                CuiHelper.DestroyUi(jugador, UiMarcador);
                CuiHelper.DestroyUi(jugador, UiVida);
            }
        }

        private void OnPlayerDisconnected(BasePlayer player, string reason)
        {
            if (player == null) return;
            QuitarMunicionOculta(player);
            RestaurarLanzables(player);
            abiertos.Remove(player.userID);
            ultimoVivos.Remove(player.userID);
            textoMarcador.Remove(player.userID);
            conGolpe.Remove(player.userID);
            datosVida.Remove(player.userID);
            golpeObjetivo.Remove(player.userID);
            golpeObjetivoId.Remove(player.userID);
            golpeDistancia.Remove(player.userID);
            golpesPendientes.Remove(player.userID);
            mueveVida.Remove(player.userID);

            // Se destruye el timer de la vista previa antes de olvidarlo
            Timer previo;
            if (timersMarcador.TryGetValue(player.userID, out previo))
            {
                if (previo != null && !previo.Destroyed) previo.Destroy();
                timersMarcador.Remove(player.userID);
            }

            AjustarTick();
        }

        private void OnEntityDeath(BaseCombatEntity entity, HitInfo info)
        {
            BasePlayer npc = entity as BasePlayer;
            if (npc == null || !botNpcs.Contains(npc)) return;

            muertosConfirmados.Add(npc.userID);

            // El arma no se suelta: se quita de la barra antes de morir (solo bots de la arena)
            if (npc.inventory != null)
            {
                foreach (Item objeto in new List<Item>(npc.inventory.containerBelt.itemList))
                    objeto.Remove();
                ItemManager.DoRemoves();
            }

            // Se apunta donde murio, por si algun objeto llega a caer igualmente
            float ahoraMuerte = Time.realtimeSinceStartup;
            muertes.RemoveAll(m => ahoraMuerte - m.Value > 4f);
            muertes.Add(new KeyValuePair<Vector3, float>(npc.transform.position, ahoraMuerte));

            Bot muerto = null;
            for (int i = 0; i < bots.Count; i++)
            {
                if (bots[i].Npc == npc)
                {
                    muerto = bots[i];
                    bots.RemoveAt(i);
                    break;
                }
            }
            botNpcs.Remove(npc);

            // Si era el pasajero de un mini, solo se anota (el mini sigue y el pasajero no reaparece solo)
            foreach (Bot bp in bots)
                if (bp.Pasajero == npc) bp.Pasajero = null;
            foreach (Caida cp in caidas)
                if (cp.Pasajero == npc) cp.Pasajero = null;

            if (muerto != null)
            {
                if (muerto.Tipo == TipoBot.MiniDoble && muerto.Mini != null && !muerto.Mini.IsDestroyed)
                    IniciarCaida(muerto); // sin piloto el mini cae como un helicoptero de verdad
                else
                    EliminarMini(muerto); // el mini de 1 persona se elimina sin dejar nada
            }

            // El jugador muerto no se borra solo: se elimina poco despues
            timer.Once(1.5f, () =>
            {
                if (npc != null && !npc.IsDestroyed) npc.Kill();
            });

            // Reaparece en el mismo hueco (mismo anillo y sector) para mantener el reparto
            if (arenaActiva && muerto != null)
                pendientes.Add(new Pendiente
                {
                    Tipo = muerto.Tipo,
                    Slot = muerto.Slot,
                    Hora = Time.realtimeSinceStartup + config.RespawnSeconds
                });
        }

        // ---------- Red de seguridad: bots a 0 de vida que no mueren ----------
        // Rust guarda la vida como float: tras restar el dano puede quedar un residuo (p. ej. 0.0000004) que no es
        // <= 0, y el juego no lo mata. Si despues de un golpe el bot tiene ~0 de vida (o esta "herido") y sigue
        // vivo, se mata aqui para que pase por OnEntityDeath como una muerte normal.
        private readonly HashSet<ulong> comprobandoMuerte = new HashSet<ulong>();

        private void ComprobarMuerte(BasePlayer bot, BaseEntity atacante)
        {
            ulong id = bot.userID;
            if (!comprobandoMuerte.Add(id)) return; // con armas automaticas solo una comprobacion por tick

            NextTick(() =>
            {
                comprobandoMuerte.Remove(id);

                try
                {
                    if (bot == null || bot.IsDestroyed || bot.IsDead() || !botNpcs.Contains(bot) || config.BotsImmortal)
                        return;

                    bool herido = bot.IsWounded();
                    if (bot.health > 0.01f && !herido) return;

                    bot.Die(new HitInfo(atacante, bot, Rust.DamageType.Generic, 1000f));
                }
                catch (Exception ex) { RegistrarError("forzar muerte", ex); }
            });
        }

        // El minihelicoptero de un piloto no se rompe ni transmite el dano al piloto.
        // Cuando el piloto muere, el mini desaparece sin explotar ni dejar nada.
        private object OnEntityTakeDamage(BaseCombatEntity entity, HitInfo info)
        {
            if (entity == null || info == null) return null;

            BasePlayer jugador = entity as BasePlayer;
            if (jugador != null)
            {
                if (botNpcs.Contains(jugador))
                {
                    // El pasajero de un mini destruido muere de verdad (aunque los bots sean inmortales)
                    if (matandoPasajero) return null;

                    // Animales, cientificos, Bradley y helicoptero del mapa no pueden danar a los bots
                    if (EsIaDelMapa(info.Initiator)) return true;

                    // Cuadros: distancia a la que esta el NPC que acaba de recibir tu golpe y su vida
                    BasePlayer atacante = info.InitiatorPlayer;
                    if ((config.ShowHitDistance || config.ShowHealth) && atacante != null && atacante != jugador &&
                        !botNpcs.Contains(atacante) && atacante.IsConnected && TienePermiso(atacante))
                        RegistrarGolpe(atacante, jugador);

                    if (config.BotsImmortal) return true;

                    // Red de seguridad: tras el dano, si el bot se ha quedado a 0 de vida sin morir, se mata
                    ComprobarMuerte(jugador, info.Initiator);

                    return null;
                }
                if (arenaActiva && config.PlayerImmortal && TienePermiso(jugador)) return true;
                return null;
            }

            if (caidas.Count > 0)
            {
                foreach (Caida cd in caidas)
                    if (cd.Mini == entity) return DanoMiniCaida(cd, entity, info);
            }

            if (minis.Count == 0) return null;

            // El mini con piloto no recibe dano ni lo pasa al piloto: al piloto solo se le hace dano disparandole a el
            if (!minis.ContainsKey(entity)) return null;

            return true;
        }

        #region Cuadros de distancia y vida

        // Datos del cuadro de vida de un jugador (lo ultimo que se mostro).
        // ColorVida es el color segun la vida (null = aun sin golpes); se aplica al texto o al fondo segun el ajuste.
        private class DatosVida
        {
            public string Texto = "";
            public string ColorVida = null;
        }

        // Bots que han muerto de verdad (lo confirma el hook de muerte): solo entonces se escribe "Muerto"
        private readonly HashSet<ulong> muertosConfirmados = new HashSet<ulong>();
        private readonly Dictionary<ulong, ulong> golpeObjetivoId = new Dictionary<ulong, ulong>();

        private readonly Dictionary<ulong, Timer> timersMarcador = new Dictionary<ulong, Timer>();
        private readonly Dictionary<ulong, string> textoMarcador = new Dictionary<ulong, string>();
        // Jugadores que ya han acertado a un NPC en esta arena: desde ese primer golpe los cuadros se quedan hasta detenerla
        private readonly HashSet<ulong> conGolpe = new HashSet<ulong>();
        private readonly Dictionary<ulong, DatosVida> datosVida = new Dictionary<ulong, DatosVida>();
        private readonly Dictionary<ulong, BasePlayer> golpeObjetivo = new Dictionary<ulong, BasePlayer>();
        private readonly Dictionary<ulong, float> golpeDistancia = new Dictionary<ulong, float>();
        private readonly HashSet<ulong> golpesPendientes = new HashSet<ulong>();
        private readonly Dictionary<ulong, bool> mueveVida = new Dictionary<ulong, bool>(); // que cuadro se esta moviendo en el panel

        // ---------- Posiciones ----------
        // Hay 12 sitios: 4 esquinas x 3 opciones (pos = esquina * 3 + opcion)
        //   opcion 0: pegado a la esquina | 1: a su lado, hacia dentro (horizontal) | 2: debajo/encima, hacia dentro (vertical)

        private int PosCaja(bool vida)
        {
            return vida ? config.HealthCorner * 3 + config.HealthSlot : config.HitCorner * 3 + config.HitSlot;
        }

        private void PonerPosCaja(bool vida, int pos)
        {
            pos = Mathf.Clamp(pos, 0, 11);
            if (vida) { config.HealthCorner = pos / 3; config.HealthSlot = pos % 3; }
            else { config.HitCorner = pos / 3; config.HitSlot = pos % 3; }
        }

        // El cuadro de vida solo se ve si esta activado Y los bots no son inmortales (con bots inmortales no tiene sentido)
        private bool VidaActiva()
        {
            return config.ShowHealth && !config.BotsImmortal;
        }

        private bool CajaActiva(bool vida)
        {
            return vida ? config.ShowHealth : config.ShowHitDistance;
        }

        // Primer sitio libre. Orden: el preferido, luego vertical (debajo/encima), luego horizontal (al lado),
        // luego la esquina y, si nada sirve, otra esquina
        private int PosLibre(int preferida, int ocupada)
        {
            int esquina = preferida / 3;
            int[] orden = { preferida % 3, 2, 1, 0 };
            for (int k = 0; k < orden.Length; k++)
            {
                int p = esquina * 3 + orden[k];
                if (p != ocupada) return p;
            }
            for (int c = 1; c < 4; c++)
            {
                int p = ((esquina + c) % 4) * 3 + preferida % 3;
                if (p != ocupada) return p;
            }
            return preferida;
        }

        // Valores validos y sin que los dos cuadros activos coincidan en el mismo sitio
        private void NormalizarCajas()
        {
            config.HitCorner = Mathf.Clamp(config.HitCorner, 0, 3);
            config.HitSlot = Mathf.Clamp(config.HitSlot, 0, 2);
            config.HealthCorner = Mathf.Clamp(config.HealthCorner, 0, 3);
            config.HealthSlot = Mathf.Clamp(config.HealthSlot, 0, 2);

            if (config.ShowHitDistance && config.ShowHealth && PosCaja(false) == PosCaja(true))
                PonerPosCaja(true, PosLibre(PosCaja(true), PosCaja(false)));
        }

        // Pulsar un sitio del panel: se mueve el cuadro elegido (y se activa si estaba apagado).
        // Si el sitio lo ocupa el otro cuadro (activo), se intercambian.
        private void ColocarCaja(bool vida, int destino)
        {
            destino = Mathf.Clamp(destino, 0, 11);
            int origen = PosCaja(vida);

            if (destino != origen && CajaActiva(!vida) && PosCaja(!vida) == destino)
                PonerPosCaja(!vida, origen);

            PonerPosCaja(vida, destino);
            if (vida) config.ShowHealth = true; else config.ShowHitDistance = true;

            // Por si el origen era un sitio viejo ya ocupado por el otro cuadro
            if (CajaActiva(!vida) && PosCaja(!vida) == destino)
                PonerPosCaja(!vida, PosLibre(destino, destino));
        }

        // Al encender un cuadro vuelve a su sitio; si ya lo ocupa el otro, va al primer hueco libre cercano
        private void ActivarCaja(bool vida)
        {
            if (vida) config.ShowHealth = true; else config.ShowHitDistance = true;

            if (CajaActiva(!vida) && PosCaja(!vida) == PosCaja(vida))
                PonerPosCaja(vida, PosLibre(PosCaja(vida), PosCaja(!vida)));
        }

        // ---------- Dibujo ----------

        // Dibuja un cuadro (borde naranja, fondo y texto a elegir) en el sitio indicado.
        // Tamano fijo en pixeles (150 x 44) con 12 px de margen: el borde mide lo mismo en cualquier pantalla.
        // Los sitios "hacia dentro" se separan 8 px del cuadro de la esquina.
        private void DibujarCaja(BasePlayer jugador, string nombre, string texto, int pos, string colorFondo, string colorTexto)
        {
            if (jugador == null || !jugador.IsConnected) return;

            int esquina = Mathf.Clamp(pos, 0, 11) / 3;
            int opcion = Mathf.Clamp(pos, 0, 11) % 3;
            int dx = opcion == 1 ? 158 : 0;
            int dy = opcion == 2 ? 52 : 0;
            bool derecha = esquina == 1 || esquina == 2;
            bool abajo = esquina == 2 || esquina == 3;

            int xMin, xMax, yMin, yMax;
            if (derecha) { xMax = -12 - dx; xMin = xMax - 150; }
            else { xMin = 12 + dx; xMax = xMin + 150; }
            if (abajo) { yMin = 12 + dy; yMax = yMin + 44; }
            else { yMax = -12 - dy; yMin = yMax - 44; }

            string ancla = (derecha ? "1" : "0") + " " + (abajo ? "0" : "1");
            string offMin = xMin.ToString(Inv) + " " + yMin.ToString(Inv);
            string offMax = xMax.ToString(Inv) + " " + yMax.ToString(Inv);

            string fondo = nombre + ".Fondo";

            // Siempre por encima de la vida, el inventario y el resto de la interfaz de Rust ("Overlay").
            // Con el panel de Arena abierto, los cuadros van a una capa (UiCapaCajas) que se crea una sola vez
            // junto al fondo del panel y ANTES que su contenido: asi el contenido, que se recrea en cada
            // pulsacion, queda siempre por encima de los cuadros y nunca se ven tapando la configuracion.
            // (Al cerrar el panel se borran con el y se vuelven a dibujar en "Overlay").
            string capa = abiertos.Contains(jugador.userID) ? UiCapaCajas : "Overlay";

            var c = new CuiElementContainer();

            // Borde naranja (el elemento exterior)
            c.Add(new CuiElement
            {
                Name = nombre,
                Parent = capa,
                DestroyUi = nombre,
                Components =
                {
                    new CuiImageComponent { Color = ColNaranja },
                    new CuiRectTransformComponent
                    {
                        AnchorMin = ancla, AnchorMax = ancla, OffsetMin = offMin, OffsetMax = offMax
                    }
                }
            });

            // Fondo: ocupa todo el cuadro menos 4 px de borde por cada lado
            c.Add(new CuiElement
            {
                Name = fondo,
                Parent = nombre,
                Components =
                {
                    new CuiImageComponent { Color = colorFondo },
                    new CuiRectTransformComponent
                    {
                        AnchorMin = "0 0", AnchorMax = "1 1", OffsetMin = "4 4", OffsetMax = "-4 -4"
                    }
                }
            });

            // Texto centrado en el fondo
            c.Add(new CuiElement
            {
                Parent = fondo,
                Components =
                {
                    new CuiTextComponent
                    {
                        Text = texto,
                        FontSize = 20,
                        Align = TextAnchor.MiddleCenter,
                        Color = colorTexto,
                        Font = FuenteNegrita
                    },
                    new CuiRectTransformComponent { AnchorMin = "0 0", AnchorMax = "1 1" }
                }
            });

            CuiHelper.AddUi(jugador, c);
        }

        private void DibujarMarcador(BasePlayer jugador, string texto)
        {
            DibujarCaja(jugador, UiMarcador, texto, PosCaja(false), ColBlanco, ColNegro);
        }

        private void DibujarVida(BasePlayer jugador)
        {
            DatosVida d;
            if (!datosVida.TryGetValue(jugador.userID, out d)) d = new DatosVida(); // en blanco hasta el primer golpe
            DibujarCajaVida(jugador, d.Texto, d.ColorVida);
        }

        // Modo texto: fondo blanco y texto de color. Modo fondo: fondo de color y texto siempre blanco.
        private void DibujarCajaVida(BasePlayer jugador, string texto, string colorVida)
        {
            string fondo = ColBlanco;
            string colorTexto = ColNegro;

            if (colorVida != null)
            {
                if (config.HealthColorBackground)
                {
                    fondo = colorVida;
                    colorTexto = ColBlanco;
                }
                else colorTexto = colorVida;
            }

            DibujarCaja(jugador, UiVida, texto, PosCaja(true), fondo, colorTexto);
        }

        // ---------- Golpes ----------

        // Un golpe a un NPC: se apunta el objetivo y la distancia, y la vida se lee en el siguiente tick
        // (este hook se ejecuta ANTES de aplicar el dano, asi se ve la vida ya descontada).
        // Con escopetas o armas automaticas llegan muchos golpes seguidos: solo se dibuja una vez por tick.
        private void RegistrarGolpe(BasePlayer jugador, BasePlayer bot)
        {
            ulong id = jugador.userID;
            golpeObjetivo[id] = bot;
            golpeObjetivoId[id] = bot.userID;
            golpeDistancia[id] = Vector3.Distance(jugador.transform.position, bot.transform.position);

            if (!golpesPendientes.Add(id)) return;

            NextTick(() =>
            {
                golpesPendientes.Remove(id);

                BasePlayer p = jugador;
                if (p == null || !p.IsConnected) return;

                conGolpe.Add(id); // a partir del primer golpe los cuadros se quedan hasta que se pare la arena

                BasePlayer objetivo;
                ulong objetivoId;
                float distancia;
                if (!golpeObjetivo.TryGetValue(id, out objetivo)) return;
                if (!golpeObjetivoId.TryGetValue(id, out objetivoId)) return;
                if (!golpeDistancia.TryGetValue(id, out distancia)) return;

                if (config.ShowHitDistance)
                {
                    string texto = distancia.ToString("0.0", Inv) + " m";
                    textoMarcador[id] = texto;
                    DibujarMarcador(p, texto);
                }

                if (VidaActiva())
                {
                    DatosVida d = CalcularVida(objetivo, objetivoId);
                    if (d != null) // si no se sabe con certeza, el cuadro no cambia
                    {
                        datosVida[id] = d;
                        DibujarVida(p);
                    }
                }
            });
        }

        // Vida real del NPC, sin redondear (hasta 2 decimales; un bot vivo nunca se ve como 0).
        // "Muerto" SOLO si el juego lo mato de verdad (el hook de muerte lo confirmo o ya esta en estado muerto,
        // lo mismo que "killed" en el combatlog). Un bot con 0 de vida que sigue vivo se muestra como "0 Vida".
        // El color sale del porcentaje respecto a su vida MAXIMA real.
        // Si el bot ya no existe y no consta que haya muerto, devuelve null y el cuadro no se toca.
        private DatosVida CalcularVida(BasePlayer bot, ulong botId)
        {
            var d = new DatosVida();

            bool existe = bot != null && !bot.IsDestroyed;

            // Un bot vivo con ~0 de vida (residuo de float) se mata en este mismo tick (ComprobarMuerte): ya cuenta como muerto
            bool porMorir = existe && !config.BotsImmortal && bot.health <= 0.01f;

            if (muertosConfirmados.Contains(botId) || (existe && bot.IsDead()) || porMorir)
            {
                d.Texto = "Muerto";
                d.ColorVida = ColVidaCritica;
                return d;
            }

            if (!existe) return null;

            float vida = bot.health;
            float max = bot.MaxHealth();
            if (max <= 0f) max = 100f;
            float pct = vida / max * 100f;

            if (vida < 0f) vida = 0f;
            string num = vida.ToString("0.##", Inv);
            if (num == "0" && vida > 0f) num = vida.ToString("0.######", Inv);
            d.Texto = num + " Vida";

            if (pct <= 20f) d.ColorVida = ColVidaCritica;
            else if (pct <= 40f) d.ColorVida = ColVidaBaja;
            else if (pct <= 60f) d.ColorVida = ColVidaMedia;
            else if (pct <= 80f) d.ColorVida = ColVidaBuena;
            else d.ColorVida = ColVidaAlta;

            return d;
        }

        private bool MarcadorVisible()
        {
            return arenaActiva && config.ShowHitDistance;
        }

        private bool VidaVisible()
        {
            return arenaActiva && VidaActiva();
        }

        // Pone o quita los cuadros a todos los jugadores con permiso segun el estado actual
        private void RefrescarMarcadores()
        {
            foreach (BasePlayer p in BasePlayer.activePlayerList)
            {
                if (p == null || !p.IsConnected || botNpcs.Contains(p) || !TienePermiso(p)) continue;

                // Los cuadros solo existen desde el primer golpe del jugador en esta arena
                bool golpeo = conGolpe.Contains(p.userID);

                if (golpeo && MarcadorVisible())
                {
                    string texto;
                    if (!textoMarcador.TryGetValue(p.userID, out texto)) texto = "";
                    DibujarMarcador(p, texto);
                }
                else
                {
                    CuiHelper.DestroyUi(p, UiMarcador);
                }

                if (golpeo && VidaVisible()) DibujarVida(p);
                else CuiHelper.DestroyUi(p, UiVida);
            }
        }

        // Vista previa al cambiar algo con la arena parada o antes del primer golpe (2.5 s)
        private void VistaPreviaMarcador(BasePlayer jugador)
        {
            // Con la arena activa y tras el primer golpe los cuadros ya estan fijos: solo se actualizan
            if (arenaActiva && conGolpe.Contains(jugador.userID))
            {
                RefrescarMarcadores();
                return;
            }

            CuiHelper.DestroyUi(jugador, UiMarcador);
            CuiHelper.DestroyUi(jugador, UiVida);

            if (config.ShowHitDistance) DibujarMarcador(jugador, "123.4 m");
            if (VidaActiva()) DibujarCajaVida(jugador, "73.5 Vida", ColVidaBuena);

            ulong id = jugador.userID;
            Timer previo;
            if (timersMarcador.TryGetValue(id, out previo) && previo != null && !previo.Destroyed) previo.Destroy();

            timersMarcador[id] = timer.Once(2.5f, () =>
            {
                if (jugador == null || !jugador.IsConnected) return;
                if (arenaActiva && conGolpe.Contains(id)) return; // ya acerto: los cuadros se quedan
                CuiHelper.DestroyUi(jugador, UiMarcador);
                CuiHelper.DestroyUi(jugador, UiVida);
            });
        }

        // Al reaparecer los cuadros se vuelven a poner
        private void OnPlayerSleepEnded(BasePlayer player)
        {
            if (player == null || !arenaActiva || !TienePermiso(player)) return;

            if (!conGolpe.Contains(player.userID)) return; // aun no ha acertado ningun golpe

            if (MarcadorVisible())
            {
                string texto;
                if (!textoMarcador.TryGetValue(player.userID, out texto)) texto = "";
                DibujarMarcador(player, texto);
            }

            if (VidaVisible()) DibujarVida(player);
        }

        #endregion

        private bool EsIaDelMapa(BaseEntity e)
        {
            return e != null && (e is BaseNpc || e is NPCPlayer || e is BradleyAPC || e is BaseHelicopter);
        }

        // ---- Animales: no hay forma fiable de impedir que persigan a un bot, asi que se quitan de la arena ----
        // Se reconocen por la ruta del prefab (no por el tipo de clase, que cambia entre versiones de Rust).
        private readonly HashSet<BaseEntity> animales = new HashSet<BaseEntity>();
        private readonly List<BaseEntity> animalesFuera = new List<BaseEntity>();

        private bool EsAnimal(BaseNetworkable e)
        {
            BaseCombatEntity c = e as BaseCombatEntity;
            if (c == null || c is BasePlayer || c is BaseCorpse) return false;

            string ruta = c.PrefabName;
            if (string.IsNullOrEmpty(ruta) || ruta.IndexOf("rust.ai/agents/", StringComparison.Ordinal) < 0) return false;
            if (ruta.IndexOf("corpse", StringComparison.Ordinal) >= 0 ||
                ruta.IndexOf("ragdoll", StringComparison.Ordinal) >= 0 ||
                ruta.IndexOf("horse", StringComparison.Ordinal) >= 0) return false;

            return true;
        }

        private void EscanearAnimales()
        {
            foreach (BaseNetworkable n in BaseNetworkable.serverEntities)
            {
                if (EsAnimal(n)) animales.Add((BaseEntity)n);
            }
        }

        private void LimpiarAnimales()
        {
            animales.RemoveWhere(a => a == null || a.IsDestroyed);

            float limite = config.Radius + 60f;
            limite *= limite;

            animalesFuera.Clear();
            foreach (BaseEntity a in animales)
            {
                float dx = a.transform.position.x - centro.x;
                float dz = a.transform.position.z - centro.z;
                if (dx * dx + dz * dz <= limite) animalesFuera.Add(a);
            }

            foreach (BaseEntity a in animalesFuera)
            {
                if (a != null && !a.IsDestroyed) a.Kill();
            }
            animalesFuera.Clear();
        }

        // Los animales y los NPC del mapa no ven a los bots de la arena como objetivo
        private object OnNpcTarget(BaseNpc npc, BaseEntity target)
        {
            BasePlayer p = target as BasePlayer;
            if (p != null && botNpcs.Contains(p)) return true;
            return null;
        }

        private object OnNpcTarget(NPCPlayer npc, BaseEntity target)
        {
            BasePlayer p = target as BasePlayer;
            if (p != null && botNpcs.Contains(p)) return true;
            return null;
        }

        // Un animal tampoco puede atacar a un bot aunque lo haya seguido
        private object CanNpcAttack(BaseNpc npc, BaseEntity target)
        {
            BasePlayer p = target as BasePlayer;
            if (p != null && botNpcs.Contains(p)) return false;
            return null;
        }

        // Los bots de la arena nunca sueltan lo que llevan en la mano
        private object CanDropActiveItem(BasePlayer player)
        {
            if (player != null && botNpcs.Contains(player)) return false;
            return null;
        }

        // Red de seguridad: cualquier objeto que caiga junto a un bot recien muerto se elimina
        private void OnEntitySpawned(BaseEntity objeto)
        {
            if (objeto == null) return;
            if (EsAnimal(objeto)) { animales.Add(objeto); return; }

            if (muertes.Count == 0) return;
            if (!(objeto is WorldItem) && !(objeto is DroppedItemContainer)) return;

            Vector3 donde = objeto.transform.position;
            float ahora = Time.realtimeSinceStartup;

            foreach (var m in muertes)
            {
                if (ahora - m.Value <= 4f && (m.Key - donde).sqrMagnitude < 25f)
                {
                    NextTick(() =>
                    {
                        if (objeto != null && !objeto.IsDestroyed) objeto.Kill();
                    });
                    return;
                }
            }
        }

        // El cuerpo de un NPC de la arena desaparece nada mas crearse
        private void OnEntitySpawned(LootableCorpse corpse)
        {
            if (corpse == null) return;

            NextTick(() =>
            {
                if (corpse == null || corpse.IsDestroyed) return;

                string nombre = corpse.playerName;
                if (nombre != null && nombre.StartsWith("Arena NPC")) corpse.Kill();
            });
        }

        // Los NPC mueren del todo en vez de quedarse heridos en el suelo
        private object OnPlayerWound(BasePlayer player, HitInfo info)
        {
            if (player != null && botNpcs.Contains(player)) return false;
            return null;
        }

        private object OnPlayerAttack(BasePlayer attacker, HitInfo info)
        {
            RecargarMunicion(attacker);
            return null;
        }

        private void OnWeaponFired(BaseProjectile projectile, BasePlayer player, ItemModProjectile mod,
            ProtoBuf.ProjectileShoot projectiles)
        {
            RecargarMunicion(player);
        }

        // Las armas no se desgastan mientras la arena esta activa
        private void OnLoseCondition(Item item, ref float amount)
        {
            if (!arenaActiva || !config.NoWeaponWear || item == null) return;
            if (item.GetHeldEntity() == null) return;

            BasePlayer dueno = item.GetOwnerPlayer();
            if (dueno == null || botNpcs.Contains(dueno) || !TienePermiso(dueno)) return;

            amount = 0f;
        }

        // ---------- Munición infinita ----------
        // La rueda de la R la dibuja el cliente con lo que cree que llevas. Se guarda un montón de cada
        // munición compatible en huecos por encima de los 24 visibles del inventario.
        private const string MunicionOculta = "arena.municion";
        private const int HuecosVisibles = 24;

        [PluginReference] private Plugin Construir;

        private bool MunicionInfinita(BasePlayer p)
        {
            if (!arenaActiva || !config.InfinitePlayerAmmo) return false;
            if (p == null || botNpcs.Contains(p) || !TienePermiso(p)) return false;

            // Si Construir ya le da munición infinita a este jugador, lo lleva él (así no se duplica nada)
            object otro = Construir?.Call("Infinito", p);
            return !(otro is bool && (bool)otro);
        }

        // ---------- Lanzables ----------
        // C4, molotov, granadas, etc.: en el cinturón se mantienen en 10 como mínimo (o en su número si es mayor).
        // Al salir del cinturón vuelven a la cantidad real.
        private const int MinimoLanzables = 10;

        private class Marca
        {
            public ulong Dueno;
            public ItemId Uid;
            public int Real, Fija; // Real: lo que de verdad tiene. Fija: lo que se muestra en el cinturón
        }

        private readonly Dictionary<Item, Marca> marcas = new Dictionary<Item, Marca>();

        private bool LanzablesInfinitos(BasePlayer p)
        {
            return arenaActiva && config.InfinitePlayerAmmo && p != null && !botNpcs.Contains(p) && TienePermiso(p);
        }

        private static List<Item> Inventario(BasePlayer p)
        {
            return p.inventory.containerBelt.itemList.Concat(p.inventory.containerMain.itemList).ToList();
        }

        private void RellenarLanzables(BasePlayer p)
        {
            if (p == null || p.inventory == null || p.IsDead() || !LanzablesInfinitos(p)) return;
            var cinturon = p.inventory.containerBelt;

            // Lo que haya salido del cinturón recupera su cantidad
            foreach (var par in marcas.Where(m => m.Value.Dueno == p.userID && m.Key.parent != cinturon).ToList())
                Desmarcar(par.Key);

            foreach (var i in cinturon.itemList.ToList())
            {
                if (!i.IsValid() || i.amount <= 0 || !(i.GetHeldEntity() is ThrownWeapon)) continue;

                Marca marca;
                if (!marcas.TryGetValue(i, out marca) || marca.Uid != i.uid)
                    marcas[i] = marca = new Marca { Dueno = p.userID, Uid = i.uid, Real = i.amount, Fija = i.amount };

                // Si le han juntado más unidades encima, se suman a las reales
                if (i.amount > marca.Fija) marca.Real += i.amount - marca.Fija;
                marca.Fija = Mathf.Max(marca.Real, MinimoLanzables);

                if (i.amount == marca.Fija) continue;
                i.amount = marca.Fija;
                i.MarkDirty();
            }
        }

        private void Desmarcar(Item item)
        {
            Marca marca;
            if (item == null || !marcas.TryGetValue(item, out marca)) return;
            marcas.Remove(item);

            if (!item.IsValid() || item.uid != marca.Uid || item.amount <= 0 || item.parent == null) return;
            item.amount = marca.Real + Mathf.Max(0, item.amount - marca.Fija);
            item.MarkDirty();
        }

        private void RestaurarLanzables(BasePlayer p)
        {
            if (p == null) return;
            foreach (var par in marcas.Where(m => m.Value.Dueno == p.userID).ToList()) Desmarcar(par.Key);
        }

        // Antes de mover, dividir o soltar un montón se le devuelve su cantidad real, para que no se duplique
        private object CanMoveItem(Item item, PlayerInventory inventario)
        {
            Olvidar(item);
            if (item == null || !marcas.ContainsKey(item)) return null;
            Desmarcar(item);
            BasePlayer p = null;
            foreach (BasePlayer jugador in BasePlayer.activePlayerList)
                if (jugador.inventory == inventario) { p = jugador; break; }
            NextTick(() => RellenarLanzables(p)); // si sigue en el cinturón, se vuelve a rellenar
            return null;
        }

        private void OnItemAction(Item item, string accion, BasePlayer p)
        {
            Olvidar(item);
            if (item == null || !marcas.ContainsKey(item)) return;
            Desmarcar(item);
            NextTick(() => RellenarLanzables(p));
        }


        // Cuchillos, lanzas, bumerán, etc.: se vigila el arma que se tiene en la mano. Si desaparece del
        // inventario sin que el jugador la haya movido, es que se ha lanzado.
        private class ArmaArrojada
        {
            public ulong Dueno, Skin;
            public ItemId Uid;
            public ItemDefinition Def;
            public Item Objeto;
            public int Hueco, Cantidad, Habia;
            public float Lanzada;
        }

        private readonly Dictionary<ulong, ArmaArrojada> armaEnMano = new Dictionary<ulong, ArmaArrojada>();
        private readonly List<ArmaArrojada> armasEnVuelo = new List<ArmaArrojada>();

        private int Unidades(BasePlayer p, ItemDefinition def)
        {
            return Inventario(p).Where(i => i.info == def).Sum(i => i.amount);
        }

        private void VigilarArmas(BasePlayer p)
        {
            if (p == null || p.inventory == null) return;
            if (p.IsDead() || p.IsSleeping() || !LanzablesInfinitos(p))
            {
                armaEnMano.Remove(p.userID);
                armasEnVuelo.RemoveAll(a => a.Dueno == p.userID);
                return;
            }

            ArmaArrojada arma;
            if (armaEnMano.TryGetValue(p.userID, out arma) && !Inventario(p).Any(i => i.uid == arma.Uid))
            {
                armaEnMano.Remove(p.userID);
                arma.Lanzada = Time.realtimeSinceStartup;
                armasEnVuelo.Add(arma);
            }

            foreach (var vuelo in armasEnVuelo.Where(a => a.Dueno == p.userID).ToList())
            {
                bool bumeran = vuelo.Def.shortname == "boomerang";

                // El bumerán ha vuelto solo: se selecciona
                if (bumeran && Unidades(p, vuelo.Def) >= vuelo.Habia)
                {
                    armasEnVuelo.Remove(vuelo);
                    Seleccionar(p, p.inventory.containerBelt.itemList.FirstOrDefault(i => i.info == vuelo.Def));
                    continue;
                }

                // En cuanto está en el suelo o clavada (ha dado en algo) se repone; si no, al pasar el tiempo máximo
                float pasado = Time.realtimeSinceStartup - vuelo.Lanzada;
                bool haCaido = vuelo.Objeto.IsValid() && vuelo.Objeto.uid == vuelo.Uid && vuelo.Objeto.GetWorldEntity() != null;
                if (!(haCaido && pasado >= 0.2f) && pasado < (bumeran ? 4f : 0.5f)) continue;
                armasEnVuelo.Remove(vuelo);

                // Lo que quedó en el suelo vale 1, para que al recogerlo no se multipliquen
                if (vuelo.Objeto.IsValid() && vuelo.Objeto.uid == vuelo.Uid) vuelo.Objeto.amount = 1;

                Item copia = ItemManager.Create(vuelo.Def, vuelo.Cantidad, vuelo.Skin);
                if (copia == null) continue;
                if (!copia.MoveToContainer(p.inventory.containerBelt, vuelo.Hueco, false)) { p.GiveItem(copia); continue; }
                Seleccionar(p, copia);
                if (bumeran) QuitarSiVuelve(p, vuelo.Uid);
            }

            var activo = p.GetActiveItem();
            if (activo == null || activo.parent != p.inventory.containerBelt) return;

            var melee = p.GetHeldEntity() as BaseMelee;
            if (activo.info.shortname != "boomerang" && (melee == null || !melee.canThrowAsProjectile))
            {
                armaEnMano.Remove(p.userID);
                return;
            }

            armaEnMano[p.userID] = new ArmaArrojada
            {
                Dueno = p.userID, Uid = activo.uid, Def = activo.info, Skin = activo.skin, Objeto = activo,
                Hueco = activo.position, Cantidad = Mathf.Max(1, activo.amount), Habia = Unidades(p, activo.info)
            };
        }

        // Si el bumerán original vuelve cuando ya se ha repuesto, se quita para no tener dos
        private void QuitarSiVuelve(BasePlayer p, ItemId uid)
        {
            timer.Repeat(0.25f, 40, () =>
            {
                if (p == null || p.inventory == null) return;
                var vuelto = Inventario(p).FirstOrDefault(i => i.uid == uid);
                if (vuelto == null) return;
                vuelto.RemoveFromContainer();
                vuelto.Remove();
                ItemManager.DoRemoves();
            });
        }

        // Si el jugador mueve o suelta el arma a propósito, no cuenta como lanzada
        private void Olvidar(Item item)
        {
            if (item == null) return;
            foreach (var par in armaEnMano.Where(a => a.Value.Uid == item.uid).ToList()) armaEnMano.Remove(par.Key);
        }

        // Pone el arma en la mano, salvo que mientras tanto se haya sacado otra cosa
        private void Seleccionar(BasePlayer p, Item item)
        {
            if (p == null || item == null) return;
            Action poner = () =>
            {
                if (p == null || p.IsDead() || p.inventory == null || !item.IsValid()) return;
                if (item.parent != p.inventory.containerBelt) return;
                var activo = p.GetActiveItem();
                if (activo != null && activo != item) return;
                if (activo == null) p.UpdateActiveItem(item.uid);
                p.ClientRPC(RpcTarget.Player("SetActiveBeltSlot", p), item.position, item.uid);
            };
            timer.Once(0.2f, poner);
            timer.Once(0.6f, poner); // por si el juego lo guarda después
        }

        // Munición que admite el arma, leída del juego
        private static bool MunicionSirve(ItemDefinition def, BaseProjectile arma)
        {
            if (def.shortname == "ammo.rocket.smoke") return false; // cohete de humo: no se ofrece
            var mod = def.GetComponent<ItemModProjectile>();
            return mod != null && (mod.ammoType & arma.primaryMagazine.definition.ammoTypes) != 0;
        }

        private void SincronizarMunicion(BasePlayer p)
        {
            var principal = p?.inventory?.containerMain;
            if (principal == null) return;

            if (LanzablesInfinitos(p)) RellenarLanzables(p);
            else RestaurarLanzables(p);

            var tipos = new List<ItemDefinition>();
            var arma = p.GetHeldEntity() as BaseProjectile;
            if (arma != null && arma.primaryMagazine != null && !p.IsDead() && !p.IsSleeping() && MunicionInfinita(p))
                tipos = ItemManager.itemList.Where(d => MunicionSirve(d, arma)).ToList();

            var ocultas = principal.itemList.Where(i => i.name == MunicionOculta).ToList();
            if (ocultas.Count == tipos.Count && ocultas.All(i => tipos.Contains(i.info)))
            {
                foreach (var i in ocultas)
                {
                    if (i.amount != i.MaxStackable()) { i.amount = i.MaxStackable(); i.MarkDirty(); }
                }
                return;
            }

            QuitarMunicionOculta(p);
            if (tipos.Count == 0) return;

            int hueco = HuecosVisibles;
            foreach (var def in tipos)
            {
                while (principal.GetSlot(hueco) != null) hueco++;
                if (principal.capacity <= hueco) principal.capacity = hueco + 1;

                var item = ItemManager.Create(def, 1);
                item.name = MunicionOculta;
                if (!item.MoveToContainer(principal, hueco, false)) { item.Remove(); continue; }
                item.amount = item.MaxStackable();
                item.MarkDirty();
            }
            p.inventory.SendSnapshot();
        }

        private void QuitarMunicionOculta(BasePlayer p)
        {
            var principal = p?.inventory?.containerMain;
            if (principal == null) return;
            var ocultas = principal.itemList.Where(i => i.name == MunicionOculta).ToList();
            if (ocultas.Count == 0) return;

            foreach (var i in ocultas) { i.RemoveFromContainer(); i.Remove(); }
            ItemManager.DoRemoves();

            int capacidad = HuecosVisibles;
            foreach (var i in principal.itemList) capacidad = Mathf.Max(capacidad, i.position + 1);
            principal.capacity = capacidad;
            p.inventory.SendSnapshot();
        }

        private void RecargarArma(BaseProjectile arma)
        {
            if (arma == null || arma.primaryMagazine == null) return;
            arma.primaryMagazine.contents = arma.primaryMagazine.capacity;
            arma.SendNetworkUpdateImmediate();
        }

        private void RecargarMunicion(BasePlayer jugador)
        {
            if (MunicionInfinita(jugador)) RecargarArma(jugador.GetHeldEntity() as BaseProjectile);
        }

        // Manda el arma actualizada al cliente, para que se vea la munición sin tener que disparar
        private void RefrescarArma(BaseProjectile arma)
        {
            Action enviar = () =>
            {
                if (arma == null || arma.IsDestroyed) return;
                arma.GetItem()?.MarkDirty();
                arma.SendNetworkUpdateImmediate();
            };
            enviar();
            timer.Once(0.2f, enviar); // segundo envío por si el cliente lo pisa al empezar su recarga
        }

        // Al elegir un tipo en la rueda del juego
        private object OnAmmoSwitch(BaseProjectile arma, BasePlayer p, ItemDefinition def)
        {
            if (arma == null || def == null || arma.primaryMagazine == null || !MunicionInfinita(p)) return null;
            if (!MunicionSirve(def, arma)) return null;

            arma.primaryMagazine.ammoType = def;
            RecargarArma(arma);
            RefrescarArma(arma);
            return true;
        }

        // Al pulsar R
        private object OnWeaponReload(BaseProjectile arma, BasePlayer p)
        {
            if (arma == null || arma.primaryMagazine == null || !MunicionInfinita(p)) return null;
            RecargarArma(arma);
            RefrescarArma(arma);
            return true;
        }

        private void OnActiveItemChanged(BasePlayer p, Item anterior, Item nuevo)
        {
            NextTick(() => SincronizarMunicion(p));
        }

        private void OnRocketLaunched(BasePlayer p, BaseEntity cohete)
        {
            RecargarMunicion(p);
        }

        // El lanzallamas gasta combustible mientras dispara, así que se rellena continuamente
        private void OnPlayerInput(BasePlayer p, InputState input)
        {
            // Antes de lanzar un explosivo se asegura que el montón está lleno (p. ej. recién dado)
            if ((input.WasJustPressed(BUTTON.FIRE_PRIMARY) || input.WasJustPressed(BUTTON.FIRE_SECONDARY))
                && p.GetHeldEntity() is ThrownWeapon) RellenarLanzables(p);

            var lanza = p.GetHeldEntity() as FlameThrower;
            if (lanza == null || lanza.ammo >= lanza.maxAmmo || !MunicionInfinita(p)) return;
            lanza.ammo = lanza.maxAmmo;
            lanza.SendNetworkUpdateImmediate();
        }

        private void OnFlameThrowerBurn(FlameThrower lanza, BaseEntity llama)
        {
            if (lanza != null && MunicionInfinita(lanza.GetOwnerPlayer())) lanza.ammo = lanza.maxAmmo;
        }

        // Granadas, C4, cargas, etc.: se devuelve la unidad lanzada
        private void OnExplosiveThrown(BasePlayer p, BaseEntity e, ThrownWeapon arma)
        {
            DevolverLanzable(p, arma);
        }

        private void OnExplosiveDropped(BasePlayer p, BaseEntity e, ThrownWeapon arma)
        {
            DevolverLanzable(p, arma);
        }

        private void DevolverLanzable(BasePlayer p, ThrownWeapon arma)
        {
            if (!LanzablesInfinitos(p)) return;
            var lanzado = arma?.GetItem();
            var def = lanzado?.info;
            NextTick(() =>
            {
                RellenarLanzables(p);
                Seleccionar(p, lanzado);
            });

            // Construir, si está activo, añade además una unidad suelta en otro hueco: se quita
            object otro = Construir?.Call("Infinito", p);
            if (def == null || !(otro is bool && (bool)otro)) return;

            var habia = Inventario(p).ToDictionary(i => i.uid, i => i.amount);
            timer.Once(0.2f, () =>
            {
                if (p == null || p.IsDead() || p.inventory == null) return;
                foreach (var i in Inventario(p))
                {
                    if (i.info != def) continue;
                    int antes;
                    if (!habia.TryGetValue(i.uid, out antes)) { i.RemoveFromContainer(); i.Remove(); }
                    else if (i.amount > antes && !marcas.ContainsKey(i)) { i.amount = antes; i.MarkDirty(); }
                }
                ItemManager.DoRemoves();
            });
        }

        // Antes de que se cree el cadáver, para que la munición oculta no acabe en él
        private void OnPlayerDeath(BasePlayer p, HitInfo info)
        {
            QuitarMunicionOculta(p);
            RestaurarLanzables(p);
        }

        #endregion

        #region Comandos

        [ChatCommand("arena")]
        private void CmdArena(BasePlayer player, string command, string[] args)
        {
            if (!TienePermiso(player))
            {
                SendReply(player, Prefijo + "No tienes permiso para usar este comando.");
                return;
            }
            MostrarUi(player, true);
        }

        [ConsoleCommand("arena.ui")]
        private void CmdUi(ConsoleSystem.Arg arg)
        {
            var jugador = arg.Player();
            if (jugador == null || !TienePermiso(jugador)) return;

            // En versiones nuevas de Rust FullString es un StringView, asi que se une desde Args
            string completo = arg.HasArgs() ? string.Join(" ", arg.Args).Trim() : "";
            int espacio = completo.IndexOf(' ');
            string accion = (espacio < 0 ? completo : completo.Substring(0, espacio)).ToLowerInvariant();
            string resto = espacio < 0 ? "" : completo.Substring(espacio + 1).Trim().Trim('"');

            string[] tok = resto.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string a1 = tok.Length > 0 ? tok[0] : "";
            string a2 = tok.Length > 1 ? tok[1] : "";

            switch (accion)
            {
                case "cerrar":
                    CuiHelper.DestroyUi(jugador, UiFondo);
                    abiertos.Remove(jugador.userID);
                    ultimoVivos.Remove(jugador.userID);
                    AjustarTick();
                    // Los cuadros vuelven a quedar por encima de la interfaz de Rust (solo con la arena activa;
                    // con la arena parada no se enseña ninguna vista previa al cerrar)
                    if (arenaActiva) RefrescarMarcadores();
                    return;

                case "refrescar":
                    break;

                case "iniciar":
                    IniciarArena(jugador);
                    break;

                case "detener":
                    DetenerArena();
                    break;

                case "set":
                    {
                        float v;
                        if (float.TryParse(a2.Replace(',', '.'), NumberStyles.Float, Inv, out v))
                            AplicarCampo(a1, v);
                    }
                    break;

                case "paso":
                    {
                        float delta;
                        if (float.TryParse(a2.Replace(',', '.'), NumberStyles.Float, Inv, out delta))
                            AplicarCampo(a1, ValorCampo(a1) + delta);
                    }
                    break;

                case "municion":
                    config.InfinitePlayerAmmo = !config.InfinitePlayerAmmo;
                    SaveConfig();
                    break;

                case "desgaste":
                    config.NoWeaponWear = !config.NoWeaponWear;
                    SaveConfig();
                    break;

                case "inmortal":
                    config.PlayerImmortal = !config.PlayerImmortal;
                    SaveConfig();
                    break;

                case "marcador":
                    if (config.ShowHitDistance) config.ShowHitDistance = false;
                    else ActivarCaja(false);
                    SaveConfig();
                    VistaPreviaMarcador(jugador);
                    break;

                case "vida":
                    if (config.ShowHealth) config.ShowHealth = false;
                    else ActivarCaja(true);
                    SaveConfig();
                    VistaPreviaMarcador(jugador);
                    break;

                case "vidafondo":
                    config.HealthColorBackground = !config.HealthColorBackground;
                    SaveConfig();
                    VistaPreviaMarcador(jugador);
                    break;

                case "mover":
                    mueveVida[jugador.userID] = a1 == "v";
                    break;

                case "caja":
                    {
                        int pos;
                        if (int.TryParse(a1, out pos))
                        {
                            bool vida;
                            mueveVida.TryGetValue(jugador.userID, out vida);
                            ColocarCaja(vida, pos);
                            SaveConfig();
                            VistaPreviaMarcador(jugador);
                        }
                    }
                    break;

                case "visible":
                    config.SpawnVisible = !config.SpawnVisible;
                    SaveConfig();
                    break;

                case "botsinmortales":
                    config.BotsImmortal = !config.BotsImmortal;
                    NormalizarCajas();
                    SaveConfig();
                    VistaPreviaMarcador(jugador); // quita o vuelve a poner el cuadro de vida
                    break;

                case "guardar":
                    GuardarRopa(jugador, resto);
                    break;

                case "borrar":
                    {
                        int idx;
                        var nombres = NombresConjuntos();
                        if (int.TryParse(a1, out idx) && idx >= 0 && idx < nombres.Count)
                        {
                            outfits.Remove(nombres[idx]);
                            SaveOutfits();
                        }
                    }
                    break;
            }

            MostrarUi(jugador);
        }

        #endregion

        #region Ajustes

        private bool TienePermiso(BasePlayer jugador)
        {
            return jugador != null &&
                   (jugador.IsAdmin || permission.UserHasPermission(jugador.UserIDString, PermAdmin));
        }

        private int Cantidad(TipoBot tipo)
        {
            switch (tipo)
            {
                case TipoBot.Quieto: return config.CantQuietos;
                case TipoBot.Correr: return config.CantCorriendo;
                case TipoBot.Caminar: return config.CantCaminando;
                case TipoBot.Mini: return config.CantMinis;
                default: return config.CantMinisDobles;
            }
        }

        private static bool EsMini(TipoBot t)
        {
            return t == TipoBot.Mini || t == TipoBot.MiniDoble;
        }

        // NPC vivos: cada mini de 2 personas cuenta 2 mientras su pasajero siga vivo
        private int NpcVivos()
        {
            int n = 0;
            foreach (Bot b in bots)
            {
                n++;
                if (b.Pasajero != null && !b.Pasajero.IsDestroyed && !b.Pasajero.IsDead()) n++;
            }
            return n;
        }

        private int TotalNpc()
        {
            return config.CantQuietos + config.CantCorriendo + config.CantCaminando + config.CantMinis + config.CantMinisDobles * 2;
        }

        private float ValorCampo(string campo)
        {
            switch (campo)
            {
                case "quietos": return config.CantQuietos;
                case "correr": return config.CantCorriendo;
                case "caminar": return config.CantCaminando;
                case "mini": return config.CantMinis;
                case "minidoble": return config.CantMinisDobles;
                case "radio": return config.Radius;
                case "reaparicion": return config.RespawnSeconds;
                case "anillos": return config.Rings;
                case "distancia": return config.MinSpawnDistance;
            }
            return 0f;
        }

        private void AplicarCampo(string campo, float valor)
        {
            switch (campo)
            {
                case "quietos":
                    config.CantQuietos = Mathf.Clamp(Mathf.RoundToInt(valor), 0, 500);
                    break;
                case "correr":
                    config.CantCorriendo = Mathf.Clamp(Mathf.RoundToInt(valor), 0, 500);
                    break;
                case "caminar":
                    config.CantCaminando = Mathf.Clamp(Mathf.RoundToInt(valor), 0, 500);
                    break;
                case "mini":
                    config.CantMinis = Mathf.Max(0, Mathf.RoundToInt(valor));
                    break;
                case "minidoble":
                    config.CantMinisDobles = Mathf.Max(0, Mathf.RoundToInt(valor));
                    break;
                case "radio":
                    config.Radius = Mathf.Clamp(Mathf.Round(valor), 10f, 2000f);
                    break;
                case "reaparicion":
                    config.RespawnSeconds = Mathf.Clamp(Mathf.Round(valor * 10f) / 10f, 1f, 600f);
                    break;
                case "anillos":
                    config.Rings = Mathf.Clamp(Mathf.RoundToInt(valor), 1, 20);
                    break;
                case "distancia":
                    config.MinSpawnDistance = Mathf.Clamp(Mathf.Round(valor), 0f, 500f);
                    break;
                default:
                    return;
            }
            SaveConfig();
        }

        private List<string> NombresConjuntos()
        {
            var lista = new List<string>(outfits.Keys);
            lista.Sort(StringComparer.OrdinalIgnoreCase);
            return lista;
        }

        private void GuardarRopa(BasePlayer jugador, string nombre)
        {
            nombre = (nombre ?? "").Trim();

            if (nombre.Length == 0)
            {
                int n = outfits.Count + 1;
                while (outfits.ContainsKey("Conjunto " + n)) n++;
                nombre = "Conjunto " + n;
            }

            var set = new OutfitSet { Name = nombre };

            foreach (Item item in jugador.inventory.containerWear.itemList)
            {
                set.Items.Add(new ItemData
                {
                    ShortName = item.info.shortname,
                    Skin = item.skin,
                    Amount = item.amount,
                    Container = "wear",
                    Slot = item.position
                });
            }

            // Si tienes un arma o herramienta en la mano, tambien se guarda
            Item activo = jugador.GetActiveItem();
            if (activo != null)
            {
                HeldEntity mano = activo.GetHeldEntity() as HeldEntity;
                if (mano is BaseProjectile || mano is BaseMelee)
                {
                    set.Items.Add(new ItemData
                    {
                        ShortName = activo.info.shortname,
                        Skin = activo.skin,
                        Amount = 1,
                        Container = "held",
                        Slot = 0
                    });
                }
            }

            if (set.Items.Count == 0)
            {
                SendReply(jugador, Prefijo + "No llevas ropa equipada ni arma en la mano para guardar.");
                return;
            }

            outfits[nombre] = set;
            SaveOutfits();
        }

        #endregion

        #region Arena

        private void IniciarArena(BasePlayer jugador)
        {
            if (arenaActiva) return;

            LimpiarRestos();

            centro = jugador.transform.position;
            idJugadorArena = jugador.userID;
            erroresMini = 0;
            errorMostrado = false;
            arenaActiva = true;
            contadorNpc = 0;
            pendientes.Clear();
            ultimoTick = Time.realtimeSinceStartup;
            cursorFrame = 0;

            if (config.RemoveAnimals) EscanearAnimales();

            arenaTimer = timer.Every(0.1f, TickArena);

            // Los cuadros no aparecen hasta el primer golpe y despues se quedan hasta detener la arena
            textoMarcador.Clear();
            datosVida.Clear();
            conGolpe.Clear();
            muertosConfirmados.Clear();
            RefrescarMarcadores(); // sin golpes todavia: solo quita cuadros o vistas previas que hubiera
        }

        private void DetenerArena()
        {
            arenaActiva = false;

            if (arenaTimer != null)
            {
                arenaTimer.Destroy();
                arenaTimer = null;
            }

            foreach (Bot b in new List<Bot>(bots))
            {
                EliminarMini(b);
                LimpiarPasajero(b);
                if (b.Npc != null && !b.Npc.IsDestroyed) b.Npc.Kill();
            }

            foreach (Caida c in new List<Caida>(caidas)) TerminarCaida(c);
            caidas.Clear();

            bots.Clear();
            botNpcs.Clear();
            minis.Clear();
            pendientes.Clear();

            LimpiarEstadosJugadores();
        }

        // Al detener la arena el jugador vuelve a su estado normal:
        //  - inmortalidad, municion infinita y sin desgaste dependen de arenaActiva (ya quedan sin efecto)
        //  - se quitan los cuadros de distancia y vida, su vista previa y los datos guardados del ultimo golpe
        private void LimpiarEstadosJugadores()
        {
            foreach (var t in timersMarcador.Values)
                if (t != null && !t.Destroyed) t.Destroy();

            timersMarcador.Clear();
            textoMarcador.Clear();
            conGolpe.Clear();
            datosVida.Clear();
            golpeObjetivo.Clear();
            golpeObjetivoId.Clear();
            golpeDistancia.Clear();
            golpesPendientes.Clear();
            muertosConfirmados.Clear();

            foreach (BasePlayer p in BasePlayer.activePlayerList)
            {
                if (p == null || !p.IsConnected) continue;
                CuiHelper.DestroyUi(p, UiMarcador);
                CuiHelper.DestroyUi(p, UiVida);
            }
        }

        private void QuitarBot(Bot b)
        {
            bots.Remove(b);
            botNpcs.Remove(b.Npc);
            EliminarMini(b);
            LimpiarPasajero(b);
            if (b.Npc != null && !b.Npc.IsDestroyed) b.Npc.Kill();
        }

        // Quita al pasajero de un mini de 2 personas (sin cuerpo ni restos)
        private void LimpiarPasajero(Bot b)
        {
            if (b == null || b.Pasajero == null) return;

            botNpcs.Remove(b.Pasajero);
            if (!b.Pasajero.IsDestroyed) b.Pasajero.Kill();
            b.Pasajero = null;
        }

        // ---- Mini sin piloto: cae con fisicas reales ----
        private class Caida
        {
            public BaseVehicle Mini;
            public BasePlayer Pasajero;
            public float Inicio;
            public float Fin;             // limite de tiempo por si nunca llega a pararse
            public float UltimoCheck;     // ultima comprobacion (para medir el tiempo real transcurrido)
            public Vector3 UltimaPos;
            public float Quieto;          // tiempo seguido sin moverse (ya aterrizo)
            public bool Destruido;        // ya esta condenado: se retira en el siguiente frame
        }

        private readonly List<Caida> caidas = new List<Caida>();

        // Daño del mini que cae:
        //  - el daño "natural" del juego se ignora y se calcula aqui segun la fuerza de cada impacto
        //  - un impacto (o un disparo) que lo destruiria no lo hace explotar: se retira sin restos
        //    y el pasajero que siga dentro muere
        private bool matandoPasajero;

        private object DanoMiniCaida(Caida cd, BaseCombatEntity mini, HitInfo info)
        {
            if (config.BotsImmortal || cd.Destruido) return true;

            // El daño por choque lo genera el propio juego (el mini ya trae el suyo): aqui solo se
            // vigila que, si fuera a destruirse, no explote ni deje restos.
            float dano = info.damageTypes.Total();
            if (dano < mini.health) return null; // lo recibe y sigue cayendo, ya con daño

            // Lo destruiria: se retira sin explosion ni restos
            cd.Destruido = true;
            BasePlayer culpable = info.InitiatorPlayer;
            NextTick(() =>
            {
                if (caidas.Remove(cd)) TerminarCaida(cd, true, culpable);
            });
            return true;
        }

        // El piloto ha muerto: se apaga el motor y se devuelven las fisicas al mini, que sigue
        // con la velocidad que llevaba y cae solo. El pasajero (si vive) cae con el.
        private void IniciarCaida(Bot b)
        {
            BaseVehicle mini = b.Mini;
            minis.Remove(mini);
            b.Mini = null;

            try
            {
                mini.flags &= ~BaseEntity.Flags.On; // motor apagado: las helices se van parando
                mini.SendNetworkUpdate();

                Rigidbody cuerpo = b.Cuerpo != null ? b.Cuerpo : mini.GetComponent<Rigidbody>();
                if (cuerpo != null)
                {
                    cuerpo.isKinematic = false;

                    // Conserva la velocidad que llevaba y un pequeño giro para que no caiga "recto"
                    Vector3 v = b.VelH;
                    v.y = b.VelV;
                    cuerpo.AddForce(v, ForceMode.VelocityChange);
                    cuerpo.AddTorque(new Vector3(UnityEngine.Random.Range(-0.4f, 0.4f), UnityEngine.Random.Range(-0.8f, 0.8f),
                        UnityEngine.Random.Range(-0.4f, 0.4f)), ForceMode.VelocityChange);
                }
            }
            catch (Exception ex)
            {
                RegistrarError("caida del mini", ex);
            }

            float ahora = Time.realtimeSinceStartup;
            caidas.Add(new Caida
            {
                Mini = mini,
                Pasajero = b.Pasajero,
                Inicio = ahora,
                Fin = ahora + 25f,
                UltimoCheck = ahora,
                UltimaPos = mini.transform.position
            });
            b.Pasajero = null;
        }

        // Cada tick: mantiene sincronizado el mini que cae y lo retira cuando ya aterrizo
        private void ProcesarCaidas(float ahora)
        {
            for (int i = caidas.Count - 1; i >= 0; i--)
            {
                Caida c = caidas[i];
                if (c.Destruido) continue; // lo retira el NextTick del daño

                bool miniPerdido = c.Mini == null || c.Mini.IsDestroyed;
                bool fin = miniPerdido || ahora >= c.Fin;

                if (!fin)
                {
                    try { c.Mini.SendNetworkUpdate_Position(); }
                    catch (Exception) { }

                    // Tiempo real desde la ultima comprobacion (el tick no siempre dura justo 0.1 s)
                    float dtReal = ahora - c.UltimoCheck;
                    c.UltimoCheck = ahora;

                    Vector3 p = c.Mini.transform.position;
                    if ((p - c.UltimaPos).sqrMagnitude < 0.0025f) c.Quieto += dtReal;
                    else
                    {
                        c.Quieto = 0f;
                        c.UltimaPos = p;
                    }

                    if (ahora - c.Inicio > 2f && c.Quieto >= 3f) fin = true;
                }

                if (fin)
                {
                    caidas.RemoveAt(i);
                    TerminarCaida(c, miniPerdido, null);
                }
            }
        }

        // Fin de la caida. Sin "destruido" el mini aterrizo entero (o se agoto el tiempo): se retira sin
        // explosion ni restos y el pasajero desaparece. Con "destruido" el pasajero que siga dentro muere.
        private void TerminarCaida(Caida c, bool destruido = false, BasePlayer culpable = null)
        {
            try
            {
                BasePlayer pas = c.Pasajero;
                c.Pasajero = null;

                if (pas != null && !pas.IsDestroyed)
                {
                    if (destruido && !pas.IsDead())
                    {
                        matandoPasajero = true;
                        try { pas.Hurt(1000f, Rust.DamageType.Collision, culpable, false); }
                        catch (Exception ex) { RegistrarError("muerte del pasajero", ex); }
                        finally { matandoPasajero = false; }
                    }

                    // Si por algun motivo sigue vivo, se retira igualmente
                    if (!pas.IsDestroyed && !pas.IsDead())
                    {
                        botNpcs.Remove(pas);
                        pas.Kill();
                    }
                }
                else if (pas != null)
                {
                    botNpcs.Remove(pas);
                }
            }
            catch (Exception ex)
            {
                RegistrarError("terminar caida", ex);
            }
            finally
            {
                // El mini se retira siempre, aunque algo haya fallado con el pasajero
                if (c.Mini != null && !c.Mini.IsDestroyed)
                {
                    VaciarCombustible(c.Mini);
                    muertes.Add(new KeyValuePair<Vector3, float>(c.Mini.transform.position, Time.realtimeSinceStartup));
                    c.Mini.Kill();
                }
                c.Mini = null;
            }
        }

        // Elimina el minihelicoptero sin explosion ni restos
        private void EliminarMini(Bot b)
        {
            if (b == null || b.Mini == null) return;

            minis.Remove(b.Mini);
            if (!b.Mini.IsDestroyed)
            {
                VaciarCombustible(b.Mini); // asi no suelta gasolina al desaparecer
                muertes.Add(new KeyValuePair<Vector3, float>(b.Mini.transform.position, Time.realtimeSinceStartup));
                b.Mini.Kill();
            }
            b.Mini = null;
        }

        private readonly HashSet<string> erroresVistos = new HashSet<string>();

        // Cada error distinto se muestra una vez con su traza completa (para poder localizarlo)
        private void RegistrarError(string donde, Exception ex)
        {
            string clave = donde + "|" + ex.GetType().Name + "|" + ex.Message;
            if (erroresVistos.Count < 30 && erroresVistos.Add(clave))
                PrintError("Error en " + donde + ": " + ex);
        }

        private void TickArena()
        {
            if (!arenaActiva) return;

            try
            {
                float ahora = Time.realtimeSinceStartup;
                ultimoTick = ahora;
                contadorTick++;

                ProcesarCaidas(ahora);

                if (!Mantener(ahora)) return;

                if (config.RemoveAnimals && contadorTick % 20 == 1) LimpiarAnimales(); // cada 2 s

                bool calcularLod = contadorTick % 5 == 0;

                // Las posiciones de los jugadores se leen una sola vez para todos los NPC
                if (calcularLod)
                {
                    posJugadores.Clear();
                    foreach (BasePlayer p in BasePlayer.activePlayerList)
                    {
                        if (p == null || !p.IsConnected || p.IsDead() || botNpcs.Contains(p)) continue;
                        posJugadores.Add(p.transform.position);
                    }
                }

                for (int i = bots.Count - 1; i >= 0; i--)
                {
                    Bot b = bots[i];

                    if (b.Npc == null || b.Npc.IsDestroyed || b.Npc.IsDead())
                    {
                        bots.RemoveAt(i);
                        if (b.Npc != null) botNpcs.Remove(b.Npc);
                        EliminarMini(b);
                        LimpiarPasajero(b);
                        continue;
                    }

                    if (b.Roto)
                    {
                        QuitarBot(b);
                        continue;
                    }

                    if (calcularLod) b.Lod = EsMini(b.Tipo) ? 1 : NivelLod(b.Npc.transform.position);
                }
            }
            catch (Exception ex)
            {
                RegistrarError("TickArena", ex);
            }
        }

        // Movimiento en OnFrame con presupuesto de tiempo solo para los NPC lejanos:
        // los cercanos (Lod 1) y los minis nunca se retrasan. Si se agotan PresupuestoMs en un frame,
        // los lejanos esperan al siguiente (acumulan dt y dan un paso mas largo, con tope de 0.25 s).
        // El cursor rota para que no sean siempre los mismos los que esperan.
        private const double PresupuestoMs = 5.0;
        private int cursorFrame;
        private readonly System.Diagnostics.Stopwatch reloj = new System.Diagnostics.Stopwatch();

        private void OnFrame(float delta)
        {
            if (!arenaActiva || bots.Count == 0) return;

            try
            {
                float ahora = Time.realtimeSinceStartup;
                redFrame = 0;
                reloj.Restart();

                int total = bots.Count;
                if (cursorFrame >= total) cursorFrame = 0;

                // Se recorre la lista completa en cada frame. El intervalo individual evita
                // recalcular la IA de los NPC antes de que les toque su siguiente paso.
                for (int k = 0; k < total && k < bots.Count; k++)
                {
                    int i = (cursorFrame + k) % bots.Count;
                    Bot b = bots[i];
                    if (b == null || b.Roto || b.Npc == null || b.Npc.IsDestroyed || b.Npc.IsDead()) continue;
                    if (b.Tipo == TipoBot.Quieto) continue;

                    // Cerca: 20 pasos/s; distancia media: 10; lejos: 5.
                    bool mini = EsMini(b.Tipo);
                    float intervalo = mini ? 0f : 0.05f * Mathf.Max(1, b.Lod);
                    float dtBot = ahora - b.UltimoMov;
                    if (dtBot < intervalo) continue;

                    // Presupuesto agotado: solo esperan los lejanos (los cercanos y los minis siguen)
                    if (!mini && b.Lod > 1 && reloj.Elapsed.TotalMilliseconds > PresupuestoMs) continue;

                    b.UltimoMov = ahora;
                    if (dtBot > 0.25f) dtBot = 0.25f;

                    try
                    {
                        if (mini) MoverMini(b, dtBot, i, ahora);
                        else MoverBot(b, dtBot, i, ahora);
                    }
                    catch (Exception ex)
                    {
                        b.Roto = true;
                        RegistrarError("mover NPC (" + b.Tipo + ")", ex);

                        if (mini && ++erroresMini >= 3 && (config.CantMinis > 0 || config.CantMinisDobles > 0))
                        {
                            config.CantMinis = 0;
                            config.CantMinisDobles = 0;
                            SaveConfig();
                            PrintError("Demasiados errores con los minihelicópteros: se ponen a 0.");
                        }
                    }
                }

                cursorFrame = (cursorFrame + 1) % Mathf.Max(1, bots.Count);
            }
            catch (Exception ex)
            {
                RegistrarError("OnFrame", ex);
            }
        }

        // Cada cuantos "pasos" piensa un NPC segun lo cerca que tenga al jugador mas proximo
        // (usa las posiciones calculadas una sola vez en TickArena)
        private int NivelLod(Vector3 pos)
        {
            float mejor = float.MaxValue;

            for (int i = 0; i < posJugadores.Count; i++)
            {
                float d = (posJugadores[i] - pos).sqrMagnitude;
                if (d < mejor) mejor = d;
            }

            if (mejor < 100f * 100f) return 1;  // cerca: 20 veces por segundo
            if (mejor < 200f * 200f) return 2;  // medio
            return 4;                           // lejos
        }

        // Mantiene la cantidad de NPC pedida de cada tipo. Devuelve false si hubo que parar la arena.
        private bool Mantener(float ahora)
        {
            foreach (TipoBot tipo in TodosLosTipos)
            {
                int maximo = Cantidad(tipo);

                // Sobran: se quitan primero los huecos de numero mas alto
                for (int i = pendientes.Count - 1; i >= 0; i--)
                    if (pendientes[i].Tipo == tipo && pendientes[i].Slot >= maximo) pendientes.RemoveAt(i);

                for (int i = bots.Count - 1; i >= 0; i--)
                    if (bots[i].Tipo == tipo && bots[i].Slot >= maximo) QuitarBot(bots[i]);

                // Faltan: se ocupan los huecos libres
                ocupadosCache.Clear();
                foreach (Bot b in bots) if (b.Tipo == tipo) ocupadosCache.Add(b.Slot);
                foreach (Pendiente p in pendientes) if (p.Tipo == tipo) ocupadosCache.Add(p.Slot);

                for (int s = 0; s < maximo; s++)
                {
                    if (!ocupadosCache.Contains(s))
                        pendientes.Add(new Pendiente { Tipo = tipo, Slot = s, Hora = ahora });
                }
            }

            // Se crean pocos por tick para no bloquear el servidor
            int creados = 0;
            for (int i = pendientes.Count - 1; i >= 0 && creados < 3; i--)
            {
                if (pendientes[i].Hora > ahora) continue;

                TipoBot tipo = pendientes[i].Tipo;
                int hueco = pendientes[i].Slot;
                int fallos = pendientes[i].Fallos;
                pendientes.RemoveAt(i);

                if (!CrearBot(tipo, hueco, fallos))
                {
                    DetenerArena();
                    return false;
                }
                creados++;
            }

            return true;
        }

        // Punto (relativo al centro) que le toca a un hueco:
        //  - el radio se reparte en anillos del mismo ancho y cada anillo recibe los mismos NPC
        //    (asi hay NPC cerca y lejos, no solo en el borde)
        //  - dentro de cada anillo los NPC se reparten por sectores de angulo, con un pequeño
        //    desplazamiento al azar para que no parezca un circulo perfecto
        // Cada tipo de NPC se reparte por separado, asi todos los tipos quedan bien repartidos.
        private Vector2 PuntoDeHueco(TipoBot tipo, int hueco)
        {
            int anillos = Mathf.Max(1, config.Rings);
            int total = Mathf.Max(1, Cantidad(tipo));

            int anillo = hueco % anillos;
            int indice = hueco / anillos;
            int enAnillo = Mathf.Max(1, (total - anillo + anillos - 1) / anillos);

            float sector = 360f / enAnillo;
            float baseAngulo = anillo * 137.5f + indice * sector; // cada anillo gira distinto
            float angulo = (baseAngulo + UnityEngine.Random.Range(-0.35f, 0.35f) * sector) * Mathf.Deg2Rad;

            float ancho = config.Radius / anillos;
            float interior = anillo * ancho;
            float radio = Mathf.Max(4f, Mathf.Lerp(interior, interior + ancho, UnityEngine.Random.Range(0.1f, 0.9f)));

            return new Vector2(Mathf.Sin(angulo) * radio, Mathf.Cos(angulo) * radio);
        }

        // true si hay algun jugador a menos de "minimo" metros (en horizontal) de ese punto
        private bool CercaDeJugador(Vector3 p, float minimo)
        {
            if (minimo <= 0f) return false;

            float min2 = minimo * minimo;
            foreach (BasePlayer j in BasePlayer.activePlayerList)
            {
                if (j == null || !j.IsConnected || j.IsDead() || botNpcs.Contains(j)) continue;

                Vector3 d = j.transform.position - p;
                if (d.x * d.x + d.z * d.z < min2) return true;
            }
            return false;
        }

        // Busca un sitio valido dentro del anillo/sector del hueco: sobre el terreno, fuera del agua,
        // sin rocas, arboles ni paredes encima y a la distancia minima de los jugadores.
        // Si su sector no tiene sitio, prueba en cualquier punto libre de la arena.
        private bool BuscarPosicion(TipoBot tipo, int hueco, bool relajarVisibilidad, out Vector3 posicion)
        {
            float minimo = Mathf.Clamp(config.MinSpawnDistance, 0f, config.Radius * 0.9f);

            // Si esta activado, el NPC solo aparece donde el jugador de la arena lo pueda ver (en cualquier
            // direccion: vale con girar). Se prefiere verlo entero; como minimo, la mitad o la cabeza.
            Vector3 ojo = Vector3.zero;
            bool exigirVista = false;
            if (config.SpawnVisible && !EsMini(tipo) && !relajarVisibilidad)
            {
                BasePlayer vigia = BasePlayer.FindByID(idJugadorArena);
                if (vigia != null && vigia.IsConnected && !vigia.IsDead())
                {
                    ojo = vigia.eyes != null ? vigia.eyes.position : vigia.transform.position + Vector3.up * 1.6f;
                    exigirVista = true;
                }
            }

            // Con arenas grandes y terreno montañoso muchos puntos quedan tapados: se prueban mas
            int intentos = exigirVista ? 72 : 24;
            int deAnillo = exigirVista ? 36 : 12;
            int mejorPuntuacion = 0;
            Vector3 mejorPunto = Vector3.zero;

            for (int i = 0; i < intentos; i++)
            {
                Vector2 o = i < deAnillo
                    ? PuntoDeHueco(tipo, hueco)
                    : UnityEngine.Random.insideUnitCircle * config.Radius;

                Vector3 p = new Vector3(centro.x + o.x, 0f, centro.z + o.y);

                // Lo mas barato primero: nada de aparecer cerca de un jugador
                if (CercaDeJugador(p, minimo)) continue;

                float altura = TerrainMeta.HeightMap != null ? TerrainMeta.HeightMap.GetHeight(p) : centro.y;
                if (altura < 0.6f) continue; // agua

                // Raycast vertical desde el cielo para sacar la altura exacta del suelo
                RaycastHit hit;
                if (!Physics.Raycast(new Vector3(p.x, altura + 100f, p.z), Vector3.down, out hit, 200f,
                    maskSuelo, QueryTriggerInteraction.Ignore))
                    continue;

                // Si el "suelo" esta muy por encima del terreno es un tejado o una roca grande
                if (hit.point.y - altura > 1.0f) continue;

                Vector3 punto = hit.point + Vector3.up * 0.1f;

                // Espacio libre: nada de aparecer dentro de un arbol, una roca o una pared
                if (Physics.CheckSphere(punto + Vector3.up * 1.0f, 0.5f, maskObstaculos,
                    QueryTriggerInteraction.Ignore))
                    continue;

                if (exigirVista)
                {
                    int vista = PartesVisibles(ojo, punto);
                    if (vista == 0) continue;

                    // Prioridad: 1) entero y sin arboles en medio, 2) entero entre arboles,
                    // 3) a medias sin arboles, 4) a medias entre arboles, ... (7 = el mejor)
                    bool limpio = !HayArbolesEnMedio(ojo, punto);
                    int puntuacion = vista * 2 + (limpio ? 1 : 0);

                    if (puntuacion >= 7)
                    {
                        posicion = punto;
                        return true;
                    }

                    if (puntuacion > mejorPuntuacion)
                    {
                        mejorPuntuacion = puntuacion;
                        mejorPunto = punto;
                    }
                    continue; // se sigue buscando uno mejor
                }

                posicion = punto;
                return true;
            }

            // Ninguno era perfecto: vale el mejor que se encontro (como minimo, se veia la cabeza)
            if (exigirVista && mejorPuntuacion > 0)
            {
                posicion = mejorPunto;
                return true;
            }

            posicion = centro + Vector3.up * 0.5f;
            return false;
        }

        // true si hay troncos junto al NPC o pegados a la linea de vision. El servidor no "ve" las hojas
        // (solo el tronco tiene colision), asi que se evitan los sitios donde las copas probablemente tapan.
        private bool HayArbolesEnMedio(Vector3 ojo, Vector3 punto)
        {
            // Arboles alrededor del NPC: sus hojas lo taparian aunque la linea este libre
            if (Physics.CheckSphere(punto + Vector3.up * 2f, 4f, maskArboles, QueryTriggerInteraction.Ignore))
                return true;

            // Arboles cerca de la linea que va del ojo al pecho del NPC
            Vector3 dir = (punto + Vector3.up * 1.0f) - ojo;
            float dist = dir.magnitude;
            if (dist < 3f) return false;

            return Physics.SphereCast(new Ray(ojo, dir / dist), 2f, dist - 1f, maskArboles,
                QueryTriggerInteraction.Ignore);
        }

        // Cuantas partes del cuerpo (cabeza, pecho, pies) se ven desde el ojo del jugador: 0 a 3
        private int PartesVisibles(Vector3 ojo, Vector3 punto)
        {
            // Tres comprobaciones explicitas: evita crear un array nuevo por cada punto probado.
            int visibles = 0;
            if (!Physics.Linecast(ojo, punto + Vector3.up * 1.6f, maskVuelo, QueryTriggerInteraction.Ignore)) visibles++;
            if (!Physics.Linecast(ojo, punto + Vector3.up * 1.0f, maskVuelo, QueryTriggerInteraction.Ignore)) visibles++;
            if (!Physics.Linecast(ojo, punto + Vector3.up * 0.3f, maskVuelo, QueryTriggerInteraction.Ignore)) visibles++;
            return visibles;
        }

        // Elimina NPC de la arena que hayan quedado de una carga anterior del plugin
        private void LimpiarRestos()
        {
            foreach (BasePlayer p in new List<BasePlayer>(BasePlayer.allPlayerList))
            {
                if (p == null || p.IsDestroyed || botNpcs.Contains(p)) continue;
                if (!p.IsConnected && p.displayName != null && p.displayName.StartsWith("Arena NPC")) p.Kill();
            }
        }

        private bool CrearBot(TipoBot tipo, int hueco, int fallos = 0)
        {
            Vector3 pos;
            if (!BuscarPosicion(tipo, hueco, fallos >= 5, out pos))
            {
                // Sin sitio libre en su sector: se reintenta en un segundo
                pendientes.Add(new Pendiente
                {
                    Tipo = tipo, Slot = hueco, Fallos = fallos + 1,
                    Hora = Time.realtimeSinceStartup + 1f
                });
                return true;
            }

            Quaternion rotInicial = Quaternion.identity;
            if (tipo == TipoBot.Quieto)
            {
                BasePlayer objetivo = BasePlayer.FindByID(idJugadorArena);
                if (objetivo == null || !objetivo.IsConnected) objetivo = JugadorMasCercano(pos);
                if (objetivo != null)
                {
                    Vector3 hacia = objetivo.transform.position - pos;
                    hacia.y = 0f;
                    if (hacia.sqrMagnitude > 0.01f) rotInicial = Quaternion.LookRotation(hacia.normalized);
                }
            }

            BaseEntity entidad = GameManager.server.CreateEntity(PrefabJugador, pos, rotInicial);
            BasePlayer npc = entidad as BasePlayer;

            if (npc == null)
            {
                PrintError("No se pudo crear el NPC. Comprueba que la ruta del prefab sea válida.");
                if (entidad != null) entidad.Kill();
                return false;
            }

            // Jugador normal sin conexion (como HumanNPC): id propio y posicion sincronizada por el juego
            npc.enableSaving = false;
            // Id con forma de Steam ID (los ids pequeños los trata el juego como bots y los registra dos veces)
            do { idUnico++; } while (BasePlayer.FindByID(IdBotBase + idUnico) != null);
            npc.userID = IdBotBase + idUnico;
            npc.UserIDString = npc.userID.ToString();
            npc.syncPosition = true;

            // Ya desde antes de aparecer mira al jugador (cuerpo, cabeza y direccion del modelo),
            // asi el estado interno del juego coincide con lo que ven los clientes.
            if (tipo == TipoBot.Quieto)
            {
                Vector3 angIni = rotInicial.eulerAngles;
                npc.viewAngles = angIni;
                npc.transform.rotation = rotInicial;
                if (npc.eyes != null) npc.eyes.rotation = rotInicial;
            }

            try
            {
                npc.Spawn();
            }
            catch (Exception ex)
            {
                RegistrarError("crear NPC", ex);
                if (!npc.IsDestroyed) npc.Kill();
                return true; // se reintenta en el siguiente tick con otro id
            }

            if (npc.IsSleeping()) npc.EndSleeping();

            contadorNpc++;
            npc.displayName = "Arena NPC #" + contadorNpc;

            // Vida maxima
            npc.InitializeHealth(100f, 100f);

            Item arma = EquiparConjunto(npc, !EsMini(tipo)); // el piloto va sentado, sin arma en la mano

            // El arma ya aparece en la mano
            if (arma != null) npc.UpdateActiveItem(arma.uid);
            npc.SendNetworkUpdateImmediate();

            // Respaldo: si el juego aun no tenia lista el arma, se vuelve a intentar un instante despues
            if (arma != null)
            {
                timer.Once(0.3f, () =>
                {
                    if (npc != null && !npc.IsDestroyed && !npc.IsDead() && arma != null &&
                        npc.GetActiveItem() != arma)
                        npc.UpdateActiveItem(arma.uid);
                });
            }

            var bot = new Bot
            {
                Tipo = tipo,
                Npc = npc,
                Slot = hueco,
                Home = pos,
                SondeoEspera = UnityEngine.Random.Range(0f, 0.2f),
                UltimoMov = Time.realtimeSinceStartup,
                PosGrupo = pos,
                AltVuelo = UnityEngine.Random.Range(28f, 48f)
            };
            bot.Mira = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * Vector3.forward;
            bots.Add(bot);
            botNpcs.Add(npc);

            if (EsMini(tipo) && !MontarMini(bot, pos))
            {
                // No se pudo: se quita este NPC y se desactiva el tipo para no repetir el error
                bots.Remove(bot);
                botNpcs.Remove(npc);
                if (!npc.IsDestroyed) npc.Kill();

                PrintError("No se pudo crear el minihelicóptero con piloto. Se pone la cantidad de este tipo a 0.");
                if (tipo == TipoBot.Mini) config.CantMinis = 0;
                else config.CantMinisDobles = 0;
                SaveConfig();
                return true;
            }

            if (tipo == TipoBot.MiniDoble) CrearPasajero(bot, pos);

            if (tipo == TipoBot.Quieto)
            {
                // Se queda parado mirando al jugador desde el primer momento.
                // Se repite una vez a 1 s por si el juego reinicia la rotacion al aparecer.
                ModelState reposo = npc.modelState;
                if (reposo != null)
                {
                    reposo.sprinting = false;
                    reposo.ducked = false;
                    reposo.onground = true;
                }

                MirarAlJugador(npc);

                // Una vez al aparecer y otra cuando el cliente ya lo tiene (con el arma en la mano).
                // Es la misma direccion que la de aparicion, asi que no hay saltos al recibir dano.
                timer.Once(0.4f, () => MirarAlJugador(npc));
            }

            return true;
        }

        private bool avisoPasajero;

        // Segunda persona de un mini de 2 personas: aparece sentada en el asiento del pasajero
        private void CrearPasajero(Bot bot, Vector3 pos)
        {
            if (bot.Mini == null || bot.Mini.IsDestroyed) return;

            BasePlayer pas = null;
            try
            {
                BaseEntity entidad = GameManager.server.CreateEntity(PrefabJugador, pos, Quaternion.identity);
                pas = entidad as BasePlayer;
                if (pas == null)
                {
                    if (entidad != null) entidad.Kill();
                    return;
                }

                pas.enableSaving = false;
                do { idUnico++; } while (BasePlayer.FindByID(IdBotBase + idUnico) != null);
                pas.userID = IdBotBase + idUnico;
                pas.UserIDString = pas.userID.ToString();
                pas.syncPosition = true;
                pas.Spawn();

                if (pas.IsSleeping()) pas.EndSleeping();

                contadorNpc++;
                pas.displayName = "Arena NPC #" + contadorNpc;
                pas.InitializeHealth(100f, 100f);
                botNpcs.Add(pas);

                Item arma = EquiparConjunto(pas, true);
                if (arma != null) pas.UpdateActiveItem(arma.uid);
                pas.SendNetworkUpdateImmediate();

                // Asiento que no es el del piloto
                if (bot.Mini.mountPoints != null)
                {
                    foreach (var punto in bot.Mini.mountPoints)
                    {
                        if (punto != null && !punto.isDriver && punto.mountable != null &&
                            punto.mountable.GetMounted() == null)
                        {
                            punto.mountable.MountPlayer(pas);
                            break;
                        }
                    }
                }

                if (pas.GetMounted() == null) bot.Mini.AttemptMount(pas, false);

                if (pas.GetMounted() == null)
                {
                    botNpcs.Remove(pas);
                    pas.Kill();
                    if (!avisoPasajero)
                    {
                        avisoPasajero = true;
                        PrintError("El pasajero no pudo sentarse en el minihelicóptero: este mini volará solo con piloto.");
                    }
                    return;
                }

                bot.Pasajero = pas;
            }
            catch (Exception ex)
            {
                RegistrarError("crear pasajero", ex);
                if (pas != null)
                {
                    botNpcs.Remove(pas);
                    if (!pas.IsDestroyed) pas.Kill();
                }
            }
        }

        private BasePlayer JugadorMasCercano(Vector3 pos)
        {
            BasePlayer mejor = null;
            float mejorDist = float.MaxValue;

            foreach (BasePlayer p in BasePlayer.activePlayerList)
            {
                if (p == null || !p.IsConnected || p.IsDead()) continue;
                float d = (p.transform.position - pos).sqrMagnitude;
                if (d < mejorDist)
                {
                    mejorDist = d;
                    mejor = p;
                }
            }

            return mejor;
        }

        // Gira al NPC hacia quien inicio la arena (o el jugador mas cercano si ya no esta)
        private void MirarAlJugador(BasePlayer npc)
        {
            if (npc == null || npc.IsDestroyed || npc.IsDead()) return;

            BasePlayer objetivo = BasePlayer.FindByID(idJugadorArena);
            if (objetivo == null || !objetivo.IsConnected || objetivo.IsDead())
                objetivo = JugadorMasCercano(npc.transform.position);
            if (objetivo == null) return;

            Vector3 d = objetivo.transform.position - npc.transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.01f) return;

            Quaternion rot = Quaternion.LookRotation(d.normalized);
            Quaternion cuerpo = Quaternion.Euler(0f, rot.eulerAngles.y, 0f);

            npc.viewAngles = rot.eulerAngles;
            npc.transform.rotation = cuerpo;
            if (npc.eyes != null) npc.eyes.rotation = cuerpo; // sin esto el juego mantiene la mirada anterior

            // Los clientes orientan el modelo con lookDir: sin esto solo giraba al recibir un disparo
            if (npc.modelState != null) npc.modelState.lookDir = d.normalized;

            // El giro del CUERPO lo toma el cliente del mensaje de posicion (con rotacion), no del
            // estado completo: por eso solo giraba al recibir dano. Se envia expresamente.
            npc.MovePosition(npc.transform.position);
            npc.SendNetworkUpdateImmediate();
            npc.SendNetworkUpdate_Position();
        }

        // Crea un minihelicoptero en el aire y sienta al NPC como piloto.
        // El mini no se mueve con fisicas: lo mueve el plugin (como al resto de NPC).
        private bool MontarMini(Bot bot, Vector3 pos)
        {
            BaseVehicle mini = null;

            try
            {
                float giroInicial = UnityEngine.Random.Range(0f, 360f);
                Quaternion rot = Quaternion.Euler(0f, giroInicial, 0f);
                mini = GameManager.server.CreateEntity(PrefabMini, pos + Vector3.up * AlturaMini, rot) as BaseVehicle;

                if (mini == null)
                {
                    PrintError("No se pudo crear el minihelicóptero. Comprueba la ruta del prefab.");
                    return false;
                }

                mini.enableSaving = false;
                mini.Spawn();
                bot.Giro = giroInicial;
                bot.Vel = 0f;

                // Sin fisicas: no cae ni choca, lo coloca el plugin cada frame
                Rigidbody cuerpo = mini.GetComponent<Rigidbody>();
                if (cuerpo != null) cuerpo.isKinematic = true;
                bot.Cuerpo = cuerpo;

                // Se sienta en el asiento del conductor (no en el primero que encuentre)
                try
                {
                    if (mini.mountPoints != null)
                    {
                        foreach (var punto in mini.mountPoints)
                        {
                            if (punto != null && punto.isDriver && punto.mountable != null)
                            {
                                punto.mountable.MountPlayer(bot.Npc);
                                break;
                            }
                        }
                    }
                }
                catch (Exception)
                {
                    // si falla se prueba el metodo general
                }

                if (bot.Npc.GetMounted() == null) mini.AttemptMount(bot.Npc, false);

                if (bot.Npc.GetMounted() == null)
                {
                    PrintError("El NPC no pudo sentarse en el minihelicóptero.");
                    mini.Kill();
                    return false;
                }
            }
            catch (Exception ex)
            {
                PrintError("Error al crear el minihelicóptero: " + ex.Message);
                if (mini != null && !mini.IsDestroyed) mini.Kill();
                return false;
            }

            bot.Mini = mini;
            bot.Home = mini.transform.position;
            bot.AltObjetivo = mini.transform.position.y;
            bot.AltSuave = mini.transform.position.y;
            bot.VelH = Vector3.zero;
            bot.Fase = UnityEngine.Random.Range(0f, 100f);
            bot.SondeoEspera = 0f;
            MantenerMotor(mini); // enciende el motor: las helices giran
            bot.UltimaMotor = Time.realtimeSinceStartup + UnityEngine.Random.Range(0f, 4f); // revisiones desfasadas entre minis
            bot.PosGrupo = mini.transform.position;
            minis[mini] = bot;
            return true;
        }

        // Devuelve el arma que lleva el conjunto (si tiene), para sacarla en la mano
        private Item EquiparConjunto(BasePlayer npc, bool conArma = true)
        {
            if (npc == null || npc.inventory == null) return null;

            npc.inventory.containerWear.Clear();

            if (outfits.Count == 0)
            {
                // Sin conjuntos guardados: ropa basica para que no vayan desnudos
                string[] basica = { "hoodie", "pants", "shoes.boots" };
                foreach (string nombre in basica)
                {
                    Item prenda = ItemManager.CreateByName(nombre, 1, 0UL);
                    if (prenda != null) prenda.MoveToContainer(npc.inventory.containerWear);
                }
                return null;
            }

            int indiceElegido = UnityEngine.Random.Range(0, outfits.Count);
            OutfitSet elegido = null;
            int indiceActual = 0;
            foreach (OutfitSet conjunto in outfits.Values)
            {
                if (indiceActual++ == indiceElegido)
                {
                    elegido = conjunto;
                    break;
                }
            }
            if (elegido == null) return null;

            Item arma = null;

            foreach (ItemData data in elegido.Items)
            {
                if (data.Container != "wear" && data.Container != "held") continue;
                if (data.Container == "held" && !conArma) continue; // sentado pilotando: sin arma

                Item item = ItemManager.CreateByName(data.ShortName, data.Amount, data.Skin);
                if (item == null) continue;

                if (data.Container == "held")
                {
                    npc.inventory.containerBelt.Clear();
                    if (item.MoveToContainer(npc.inventory.containerBelt)) arma = item;
                }
                else
                {
                    item.MoveToContainer(npc.inventory.containerWear);
                }
            }

            return arma;
        }

        #endregion

        #region Movimiento de los NPC

        private const int MaxRedPorFrame = 2;   // limite de actualizaciones completas de red por frame
        private int redFrame;

        private void ElegirMeta(Bot b, Vector3 pos)
        {
            b.Lado = UnityEngine.Random.value < 0.5f ? 1f : -1f;
            b.MetaHasta = Time.time + UnityEngine.Random.Range(15f, 40f);
            b.SondeoEspera = 0f;
            b.TieneMeta = true;

            float patrulla = Mathf.Clamp(config.Radius / Mathf.Max(1, config.Rings) * 1.5f, 15f, 60f);
            float lejos = config.RoamFullArena ? 400f : 36f; // distancia minima al punto elegido (al cuadrado)

            for (int i = 0; i < 10; i++)
            {
                Vector3 p;

                if (config.RoamFullArena)
                {
                    // Libertad total: cualquier punto de la arena
                    Vector2 r = UnityEngine.Random.insideUnitCircle * config.Radius;
                    p = new Vector3(centro.x + r.x, 0f, centro.z + r.y);
                }
                else
                {
                    // Patrulla solo por la zona donde aparecio
                    Vector2 r = UnityEngine.Random.insideUnitCircle * patrulla;
                    p = new Vector3(b.Home.x + r.x, 0f, b.Home.z + r.y);
                    if ((new Vector2(p.x - centro.x, p.z - centro.z)).sqrMagnitude > config.Radius * config.Radius) continue;
                }

                if (TerrainMeta.HeightMap != null && TerrainMeta.HeightMap.GetHeight(p) < 0.6f) continue; // agua
                if ((new Vector2(p.x - pos.x, p.z - pos.z)).sqrMagnitude < lejos) continue; // muy cerca

                b.Meta = p;
                return;
            }

            // Sin sitio bueno: una meta cercana al azar
            Vector2 q = UnityEngine.Random.insideUnitCircle.normalized * 15f;
            b.Meta = new Vector3(pos.x + q.x, 0f, pos.z + q.y);
        }

        private float ultimoAlto; // altura del ultimo obstaculo saltable medido por Sondear

        // Impulso justo para pasar: los pies solo tienen que subir hasta ~0.3 m por debajo del borde
        private float ImpulsoPara(float alto)
        {
            float h = Mathf.Clamp(alto - 0.3f, 0.45f, 1.3f);
            return Mathf.Sqrt(2f * Gravedad * h);
        }

        private float AlturaSuelo(Vector3 p)
        {
            RaycastHit hit;
            if (Physics.Raycast(new Vector3(p.x, p.y + 1.2f, p.z), Vector3.down, out hit, 100f,
                maskSuelo, QueryTriggerInteraction.Ignore))
                return hit.point.y;

            return TerrainMeta.HeightMap != null ? TerrainMeta.HeightMap.GetHeight(p) : p.y;
        }

        // El cuerpo del NPC es una capsula: la parte baja queda a 0.45 m del suelo, asi que los
        // escalones pequeños se suben andando y todo lo demas cuenta como obstaculo.
        private bool Bloqueado(Vector3 pos, Vector3 mov, out RaycastHit hit)
        {
            float dist = mov.magnitude;
            if (dist < 0.0001f)
            {
                hit = default(RaycastHit);
                return false;
            }

            return Physics.CapsuleCast(pos + Vector3.up * 0.75f, pos + Vector3.up * 1.5f, 0.3f, mov / dist,
                out hit, dist + 0.1f, maskObstaculos, QueryTriggerInteraction.Ignore);
        }

        // 0 = camino libre, 1 = obstaculo que se puede saltar, 2 = bloqueado
        private int Sondear(Vector3 pos, Vector3 dir, float alcance)
        {
            // Agua delante
            Vector3 delante = pos + dir * alcance;
            if (TerrainMeta.HeightMap != null && TerrainMeta.HeightMap.GetHeight(delante) < 0.3f) return 2;

            RaycastHit hit;

            // Todo el cuerpo (de las rodillas a la cabeza): paredes, vallas, rocas, arboles...
            if (!Physics.CapsuleCast(pos + Vector3.up * 0.7f, pos + Vector3.up * 1.5f, 0.25f, dir, out hit, alcance,
                maskObstaculos, QueryTriggerInteraction.Ignore))
                return 0;

            // Hay algo delante: se mide cuanto de alto es
            Vector3 arriba = hit.point + dir * 0.3f;
            arriba.y = pos.y + 2.4f;

            RaycastHit techo;
            if (!Physics.Raycast(arriba, Vector3.down, out techo, 2.4f, maskObstaculos,
                QueryTriggerInteraction.Ignore))
                return 2; // muy alto o muy fino para pasar por encima

            float alto = techo.point.y - pos.y;

            if (alto < 0.45f) return 0;
            if (alto > AlturaMaxSalto) return 2;

            // Que haya sitio libre por encima para pasar
            if (Physics.Raycast(pos + Vector3.up * (alto + 1.0f), dir, hit.distance + 1f, maskObstaculos,
                QueryTriggerInteraction.Ignore))
                return 2;

            // Se salta cuando esta cerca; si esta lejos se sigue corriendo
            ultimoAlto = alto;
            return hit.distance <= 1.2f ? 1 : 0;
        }

        private Vector3 Esquivar(Vector3 pos, Vector3 dir, float lado, float alcance, out bool salto)
        {
            salto = false;

            int tipo = Sondear(pos, dir, alcance);
            if (tipo == 0) return dir;
            if (tipo == 1)
            {
                salto = true;
                return dir;
            }

            // Bloqueado: se prueba a rodear hacia un lado y hacia el otro
            foreach (float angulo in AngulosEsquivar)
            {
                for (int s = 0; s < 2; s++)
                {
                    float giro = (s == 0 ? lado : -lado) * angulo;
                    Vector3 d = Quaternion.Euler(0f, giro, 0f) * dir;

                    int t = Sondear(pos, d, alcance);
                    if (t == 0) return d;
                    if (t == 1)
                    {
                        salto = true;
                        return d;
                    }
                }
            }

            return -dir; // atrapado: da media vuelta
        }

        private void MoverBot(Bot b, float dt, int indice, float ahora)
        {
            BasePlayer npc = b.Npc;
            Vector3 pos = npc.transform.position;

            b.SaltoEspera -= dt;

            // Si se ha salido de la arena, vuelve hacia dentro
            float dx = pos.x - centro.x, dz = pos.z - centro.z;
            float limite = config.Radius + 5f;
            if (dx * dx + dz * dz > limite * limite)
            {
                b.Meta = new Vector3(centro.x + dx * 0.5f, 0f, centro.z + dz * 0.5f);
                b.TieneMeta = true;
                b.MetaHasta = Time.time + 10f;
            }

            Vector3 haciaMeta = new Vector3(b.Meta.x - pos.x, 0f, b.Meta.z - pos.z);
            if (!b.TieneMeta || haciaMeta.sqrMagnitude < 6f || Time.time > b.MetaHasta)
            {
                ElegirMeta(b, pos);
                haciaMeta = new Vector3(b.Meta.x - pos.x, 0f, b.Meta.z - pos.z);
            }

            if (haciaMeta.sqrMagnitude < 0.01f) return;

            Vector3 dir = haciaMeta.normalized;
            float vel = b.Tipo == TipoBot.Caminar ? config.WalkSpeed : config.RunSpeed;
            float alcance = Mathf.Max(1.3f, vel * 0.45f); // corriendo mira mas lejos

            // Se sondean los obstaculos 5 veces por segundo (o ya, si acaba de chocar)
            b.SondeoEspera -= dt;
            if (b.SondeoEspera <= 0f)
            {
                b.SondeoEspera = 0.2f;

                // Si esta rodeando un obstaculo y el rumbo sigue libre, mantiene el rodeo
                if (Time.time < b.EsquivarHasta && Sondear(pos, b.DirEsq, alcance) == 0)
                {
                    // sin cambios
                }
                else
                {
                    bool s;
                    Vector3 d = Esquivar(pos, dir, b.Lado, alcance, out s);
                    b.DirEsq = d;
                    b.SaltoEsq = s;
                    if (s) b.AltoSalto = ultimoAlto;
                    if (Vector3.Dot(d, dir) < 0.99f) b.EsquivarHasta = Time.time + 0.6f;
                }
            }
            dir = b.DirEsq;

            if (b.SaltoEsq && !b.EnAire && b.SaltoEspera <= 0f)
            {
                b.EnAire = true;
                b.VelY = ImpulsoPara(b.AltoSalto);
                b.SaltoEspera = 0.6f;
            }
            b.SaltoEsq = false;

            // El giro es suave y el NPC avanza hacia donde mira: sin cambios bruscos de direccion
            Vector3 mira = Vector3.Slerp(b.Mira, dir, Mathf.Clamp01(dt * 8f));
            if (mira.sqrMagnitude < 0.001f) mira = dir;
            b.Mira = mira.normalized;

            // Movimiento horizontal: nunca atraviesa nada. Si choca, resbala por la pared
            Vector3 mov = b.Mira * vel * dt;
            RaycastHit golpe;
            if (Bloqueado(pos, mov, out golpe))
            {
                Vector3 n = golpe.normal;
                n.y = 0f;

                bool resbala = false;
                if (n.sqrMagnitude > 0.0001f)
                {
                    Vector3 lateral = Vector3.ProjectOnPlane(mov, n.normalized);
                    RaycastHit golpe2;
                    if (lateral.sqrMagnitude > 0.00001f && !Bloqueado(pos, lateral, out golpe2))
                    {
                        mov = lateral;
                        resbala = true;
                    }
                }

                if (!resbala) mov = Vector3.zero;

                // Que vuelva a mirar el camino ya mismo: salta si se puede o rodea si no
                b.SondeoEspera = 0f;
                b.EsquivarHasta = 0f;
            }

            Vector3 nueva = pos + mov;
            float suelo = AlturaSuelo(nueva);

            if (b.EnAire)
            {
                b.VelY -= Gravedad * dt;
                nueva.y = pos.y + b.VelY * dt;

                if (b.VelY <= 0f && nueva.y <= suelo)
                {
                    nueva.y = suelo;
                    b.EnAire = false;
                    b.VelY = 0f;
                }
            }
            else
            {
                float subida = suelo - pos.y;

                if (subida > 0.6f)
                {
                    if (subida <= AlturaMaxSalto && b.SaltoEspera <= 0f)
                    {
                        // Escalon alto: salta para subirlo (no avanza este paso)
                        b.EnAire = true;
                        b.VelY = ImpulsoPara(subida);
                        b.SaltoEspera = 0.6f;
                        nueva = pos;
                    }
                    else
                    {
                        // Demasiado alto: busca otra meta
                        b.TieneMeta = false;
                        return;
                    }
                }
                else if (pos.y - suelo > 0.5f)
                {
                    // Se acaba el suelo: empieza a caer
                    b.EnAire = true;
                    b.VelY = 0f;
                    nueva.y = pos.y;
                }
                else
                {
                    // Suaviza el cambio de altura para que no vibre al subir o bajar relieve
                    nueva.y = Mathf.Abs(suelo - pos.y) < 0.02f
                        ? suelo
                        : Mathf.Lerp(pos.y, suelo, Mathf.Clamp01(dt * 15f));
                }
            }

            // Si se queda atascado, cambia de meta (y de lado preferido para rodear)
            float movido = new Vector2(nueva.x - pos.x, nueva.z - pos.z).magnitude;
            if (movido < vel * dt * 0.3f && !b.EnAire) b.Atasco += dt;
            else b.Atasco = 0f;

            if (b.Atasco > 1.2f)
            {
                b.Atasco = 0f;
                b.Lado = -b.Lado;
                b.TieneMeta = false;
            }

            npc.MovePosition(nueva);

            // Hacia donde mira
            if (npc.modelState != null) npc.modelState.lookDir = b.Mira;
            Quaternion rot = Quaternion.LookRotation(b.Mira);
            npc.viewAngles = rot.eulerAngles;
            npc.transform.rotation = Quaternion.Euler(0f, rot.eulerAngles.y, 0f);

            // Animacion: siempre corriendo, y en el aire mientras salta
            ModelState estado = npc.modelState;
            bool cambioAnim = false;
            if (estado != null)
            {
                bool enSuelo = !b.EnAire;
                cambioAnim = estado.onground != enSuelo;
                estado.sprinting = b.Tipo != TipoBot.Caminar;
                estado.ducked = false;
                estado.onground = enSuelo;
            }

            // Red: la posicion la sincroniza el propio juego (syncPosition). El estado completo
            // (animacion) es lo mas caro: solo se envia si cambia (salto/aterrizaje) o cada ~1.5 s,
            // y nunca mas de MaxRedPorFrame por frame (el resto espera al siguiente).
            if ((cambioAnim || ahora - b.UltimaCompleta >= 1.5f) && redFrame < MaxRedPorFrame)
            {
                b.UltimaCompleta = ahora;
                npc.SendNetworkUpdate();
                redFrame++;
            }

            // Cambiar de grupo de red tambien es caro: solo cuando se ha alejado bastante (16 m)
            if ((nueva - b.PosGrupo).sqrMagnitude > 256f && redFrame < MaxRedPorFrame)
            {
                b.PosGrupo = nueva;
                npc.UpdateNetworkGroup();
                redFrame++;
            }
        }

        // ---------------- Minihelicoptero ----------------

        private void ElegirMetaMini(Bot b, Vector3 pos)
        {
            b.TieneMeta = true;
            b.MetaHasta = Time.time + UnityEngine.Random.Range(25f, 60f);
            b.Lado = UnityEngine.Random.value < 0.5f ? 1f : -1f;

            float patrulla = Mathf.Clamp(config.Radius / Mathf.Max(1, config.Rings) * 3f, 40f, 150f);

            for (int i = 0; i < 8; i++)
            {
                Vector3 p;

                if (config.RoamFullArena)
                {
                    Vector2 r = UnityEngine.Random.insideUnitCircle * config.Radius;
                    p = new Vector3(centro.x + r.x, 0f, centro.z + r.y);
                }
                else
                {
                    Vector2 r = UnityEngine.Random.insideUnitCircle * patrulla;
                    p = new Vector3(b.Home.x + r.x, 0f, b.Home.z + r.y);
                    if ((new Vector2(p.x - centro.x, p.z - centro.z)).sqrMagnitude > config.Radius * config.Radius) continue;
                }

                if ((new Vector2(p.x - pos.x, p.z - pos.z)).sqrMagnitude < 3600f) continue; // a menos de 60 m

                b.Meta = p;
                return;
            }

            b.Meta = new Vector3(centro.x, 0f, centro.z);
        }

        // Altura maxima del terreno aqui y a lo largo del rumbo (para subir antes de una montaña)
        private float TerrenoMax(Vector3 pos, Vector3 dir, float alcance)
        {
            if (TerrainMeta.HeightMap == null) return 0f;

            float m = TerrainMeta.HeightMap.GetHeight(pos);
            for (int i = 1; i <= 4; i++)
            {
                float h = TerrainMeta.HeightMap.GetHeight(pos + dir * (alcance * i / 4f));
                if (h > m) m = h;
            }
            return m;
        }

        // Mira el camino del helicoptero: terreno, edificios, torres y arboles.
        // Decide si sube, frena o gira para esquivar.
        private void SondearVuelo(Bot b, Vector3 pos, float ahora)
        {
            float alcance = Mathf.Max(45f, b.Vel * 3.5f);
            Vector3 fwd = Quaternion.Euler(0f, b.Giro, 0f) * Vector3.forward;

            b.AltObjetivo = TerrenoMax(pos, fwd, alcance) + b.AltVuelo;
            b.Frenar = false;

            RaycastHit hit;
            if (Physics.SphereCast(pos, 3.5f, fwd, out hit, alcance, maskVuelo, QueryTriggerInteraction.Ignore))
            {
                b.Frenar = true;

                // 1) Por encima, si el obstaculo es bajo
                if (!Physics.SphereCast(pos + Vector3.up * 25f, 3.5f, fwd, out hit, alcance, maskVuelo,
                    QueryTriggerInteraction.Ignore))
                {
                    b.AltObjetivo = Mathf.Max(b.AltObjetivo, pos.y + 25f);
                }

                // 2) Girando hacia un lado libre
                bool encontrado = false;
                for (int a = 0; a < AngulosVuelo.Length && !encontrado; a++)
                {
                    for (int s = 0; s < 2 && !encontrado; s++)
                    {
                        float signo = s == 0 ? b.Lado : -b.Lado;
                        Vector3 d = Quaternion.Euler(0f, b.Giro + signo * AngulosVuelo[a], 0f) * Vector3.forward;

                        if (!Physics.SphereCast(pos, 3.5f, d, out hit, alcance * 0.8f, maskVuelo,
                            QueryTriggerInteraction.Ignore))
                        {
                            b.Desvio = signo * AngulosVuelo[a];
                            b.DesvioHasta = ahora + 1.5f; // mantiene el rodeo para no zigzaguear
                            encontrado = true;
                        }
                    }
                }
            }
            else if (ahora > b.DesvioHasta)
            {
                b.Desvio = 0f;
            }
        }

        // Deposito de gasolina del mini (por reflexion, para no depender de la version del juego)
        private System.Reflection.MethodInfo miSistemaComb;
        private System.Reflection.MethodInfo miContenedorComb;

        private StorageContainer ContenedorCombustible(BaseVehicle mini)
        {
            try
            {
                if (mini == null) return null;

                // La reflexion se resuelve una sola vez (antes se repetia por cada mini y cada segundo);
                // si no se encuentra el metodo, se vuelve a intentar en la siguiente llamada
                if (miSistemaComb == null) miSistemaComb = mini.GetType().GetMethod("GetFuelSystem");
                if (miSistemaComb == null) return null;

                object sistema = miSistemaComb.Invoke(mini, null);
                if (sistema == null) return null;

                if (miContenedorComb == null) miContenedorComb = sistema.GetType().GetMethod("GetFuelContainer");
                return miContenedorComb != null ? miContenedorComb.Invoke(sistema, null) as StorageContainer : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // Mantiene un poco de gasolina en el deposito del mini
        private void PonerCombustible(BaseVehicle mini)
        {
            try
            {
                StorageContainer cont = ContenedorCombustible(mini);
                if (cont == null || cont.inventory == null) return;

                int cantidad = 0;
                foreach (Item it in cont.inventory.itemList) cantidad += it.amount;
                if (cantidad >= 20) return;

                Item gasolina = ItemManager.CreateByName("lowgradefuel", 50);
                if (gasolina != null && !gasolina.MoveToContainer(cont.inventory)) gasolina.Remove();
            }
            catch (Exception)
            {
                // si no se puede, el mini sigue volando igualmente
            }
        }

        private void VaciarCombustible(BaseVehicle mini)
        {
            try
            {
                StorageContainer cont = ContenedorCombustible(mini);
                if (cont == null || cont.inventory == null) return;

                foreach (Item it in new List<Item>(cont.inventory.itemList)) it.Remove();
                ItemManager.DoRemoves();
            }
            catch (Exception)
            {
                // sin deposito accesible no hay nada que vaciar
            }
        }

        // Mantiene el motor encendido: asi giran las helices
        private void MantenerMotor(BaseVehicle mini)
        {
            if (!config.MiniMotorEncendido || mini == null || mini.IsDestroyed) return;

            // Sin combustible el juego apaga el motor y las helices se paran
            PonerCombustible(mini);

            try
            {
                if ((mini.flags & BaseEntity.Flags.On) == 0)
                {
                    mini.flags |= BaseEntity.Flags.On;
                    mini.SendNetworkUpdate();
                }
            }
            catch (Exception)
            {
                // si no se puede, el mini vuela igualmente con las helices paradas
            }
        }

        // Vuela como un helicoptero de verdad (sin fisicas, pero con su misma dinamica):
        //  - acelera y frena poco a poco, y reduce la velocidad al girar fuerte
        //  - gira con una velocidad de giro limitada y se inclina (alabeo) hacia el lado del giro
        //  - cabecea hacia delante al acelerar y hacia atras al frenar
        //  - sube y baja con velocidad vertical limitada, siguiendo el relieve
        //  - esquiva edificios, torres y arboles (por encima o por un lado) y nunca los atraviesa
        private void MoverMini(Bot b, float dt, int indice, float ahora)
        {
            BaseVehicle mini = b.Mini;

            if (mini == null || mini.IsDestroyed)
            {
                // Si el mini desaparece, el piloto tambien
                if (b.Npc != null && !b.Npc.IsDestroyed) b.Npc.Kill();
                return;
            }

            // El juego puede volver a activar las fisicas al sentar al piloto: se desactivan siempre
            if (b.Cuerpo != null && !b.Cuerpo.isKinematic) b.Cuerpo.isKinematic = true;

            if (ahora - b.UltimaMotor > 1f)
            {
                b.UltimaMotor = ahora;
                MantenerMotor(mini);
            }

            Vector3 pos = mini.transform.position;
            float vMax = Mathf.Max(3f, config.MiniSpeed);

            // ----- Destino -----
            Vector3 haciaMeta = new Vector3(b.Meta.x - pos.x, 0f, b.Meta.z - pos.z);
            if (!b.TieneMeta || haciaMeta.sqrMagnitude < 1600f || Time.time > b.MetaHasta)
            {
                ElegirMetaMini(b, pos);
                haciaMeta = new Vector3(b.Meta.x - pos.x, 0f, b.Meta.z - pos.z);
            }

            // ----- Obstaculos (5 veces por segundo) -----
            b.SondeoEspera -= dt;
            if (b.SondeoEspera <= 0f)
            {
                b.SondeoEspera = 0.2f;
                SondearVuelo(b, pos, ahora);
            }

            // ----- Rumbo: gira con velocidad limitada, mas despacio cuanto mas rapido va -----
            float rumbo = Mathf.Atan2(haciaMeta.x, haciaMeta.z) * Mathf.Rad2Deg + b.Desvio;
            float error = Mathf.DeltaAngle(b.Giro, rumbo);

            float maxGiro = Mathf.Lerp(55f, 28f, Mathf.Clamp01(b.Vel / vMax)); // grados por segundo
            float giroObj = Mathf.Clamp(error * 1.3f, -maxGiro, maxGiro);
            b.VelGiro = Mathf.MoveTowards(b.VelGiro, giroObj, 70f * dt);
            b.Giro = Mathf.Repeat(b.Giro + b.VelGiro * dt, 360f);

            // ----- Velocidad: acelera poco a poco y frena antes de giros cerrados u obstaculos -----
            float velObj = vMax * Mathf.Lerp(1f, 0.3f, Mathf.Clamp01(Mathf.Abs(error) / 100f));
            if (b.Frenar) velObj *= 0.4f;

            float velAntes = b.Vel;
            b.Vel = Mathf.MoveTowards(b.Vel, velObj, (velObj > b.Vel ? 4f : 7f) * dt);
            float aceleracion = (b.Vel - velAntes) / Mathf.Max(0.001f, dt);

            // ----- Altura: sube y baja con suavidad siguiendo el relieve -----
            // La altura objetivo cambia poco a poco (sube rapido si hace falta, baja despacio)
            b.AltSuave = Mathf.MoveTowards(b.AltSuave, b.AltObjetivo, (b.AltObjetivo > b.AltSuave ? 10f : 3f) * dt);
            float vertObj = Mathf.Clamp((b.AltSuave - pos.y) * 0.5f, -4f, 6f);
            if (TerrainMeta.HeightMap != null && pos.y - TerrainMeta.HeightMap.GetHeight(pos) < 12f)
                vertObj = Mathf.Max(vertObj, 6f); // demasiado cerca del suelo: sube ya
            b.VelV = Mathf.MoveTowards(b.VelV, vertObj, 3f * dt);

            // ----- Movimiento: no atraviesa nada -----
            Vector3 fwd = Quaternion.Euler(0f, b.Giro, 0f) * Vector3.forward;
            // Inercia: la velocidad real sigue al morro con retraso, asi en las curvas derrapa un poco
            b.VelH = Vector3.Lerp(b.VelH, fwd * b.Vel, 1f - Mathf.Exp(-dt * 1.8f));
            Vector3 mov = b.VelH * dt;
            mov.y = b.VelV * dt;

            // Balanceo suave de hover (distinto en cada piloto)
            float tb = ahora + b.Fase;
            mov += new Vector3(Mathf.Sin(tb * 0.7f), Mathf.Sin(tb * 1.3f) * 0.6f, Mathf.Cos(tb * 0.5f)) * 0.35f * dt;

            float dist = mov.magnitude;
            RaycastHit golpe;
            if (dist > 0.0001f && Physics.SphereCast(pos, 2.5f, mov / dist, out golpe, dist + 0.5f, maskVuelo,
                QueryTriggerInteraction.Ignore))
            {
                // Choque inminente: se detiene, sube y vuelve a mirar el camino
                b.Vel *= 0.5f;
                b.VelH *= 0.5f;
                b.SondeoEspera = 0f;
                mov = Vector3.up * 3f * dt;
            }

            // ----- Actitud: inclinacion como un helicoptero -----
            float cabeceoObj = Mathf.Clamp(Mathf.Lerp(0f, 14f, b.Vel / vMax) - aceleracion * 1.5f, -10f, 18f)
                               + Mathf.Sin(tb * 0.9f) * 0.8f;
            // Se inclina mas al girar cuanto mas rapido va (como una curva de verdad)
            float alabeoObj = -Mathf.Clamp(b.VelGiro / 55f, -1f, 1f) * 25f * (0.4f + 0.6f * Mathf.Clamp01(b.Vel / vMax))
                              + Mathf.Sin(tb * 1.3f) * 0.8f; // un pequeño balanceo
            float suave = 1f - Mathf.Exp(-dt * 2.5f);
            b.Cabeceo = Mathf.Lerp(b.Cabeceo, cabeceoObj, suave);
            b.Alabeo = Mathf.Lerp(b.Alabeo, alabeoObj, suave);

            b.Mira = fwd;
            Vector3 nueva = pos + mov;

            mini.transform.SetPositionAndRotation(nueva, Quaternion.Euler(b.Cabeceo, b.Giro, b.Alabeo));

            // Cada paso se envia a la red: asi los clientes reciben las posiciones a intervalos regulares
            b.UltimaRed = ahora;
            mini.SendNetworkUpdate_Position();

            if (ahora - b.UltimaCompleta >= 1f)
            {
                b.UltimaCompleta = ahora;
                mini.UpdateNetworkGroup();
            }
        }

        #endregion

        #region Interfaz

        private string Num(float v)
        {
            return v.ToString("0.####", Inv);
        }

        private string Anc(float x, float y)
        {
            return Num(x) + " " + Num(y);
        }

        private string Panel(CuiElementContainer c, string parent, string color, float x0, float y0, float x1, float y1,
            string nombre = null)
        {
            return c.Add(new CuiPanel
            {
                Image = { Color = color },
                RectTransform = { AnchorMin = Anc(x0, y0), AnchorMax = Anc(x1, y1) }
            }, parent, nombre);
        }

        private void Etiqueta(CuiElementContainer c, string parent, string texto, int tam, string color,
            TextAnchor alineado, float x0, float y0, float x1, float y1, bool negrita = false)
        {
            c.Add(new CuiLabel
            {
                Text =
                {
                    Text = texto,
                    FontSize = tam,
                    Align = alineado,
                    Color = color,
                    Font = negrita ? FuenteNegrita : FuenteNormal
                },
                RectTransform = { AnchorMin = Anc(x0, y0), AnchorMax = Anc(x1, y1) }
            }, parent);
        }

        private void Boton(CuiElementContainer c, string parent, string texto, string comando, bool activo,
            float x0, float y0, float x1, float y1, int tam = 12,
            string fondoOff = ColNaranjaClaro, string textoOff = ColNaranjaOsc)
        {
            c.Add(new CuiButton
            {
                Button = { Command = comando, Color = activo ? ColNaranja : fondoOff },
                RectTransform = { AnchorMin = Anc(x0, y0), AnchorMax = Anc(x1, y1) },
                Text =
                {
                    Text = texto,
                    FontSize = tam,
                    Align = TextAnchor.MiddleCenter,
                    Color = activo ? ColBlanco : textoOff,
                    Font = FuenteNegrita
                }
            }, parent);
        }

        private void Interruptor(CuiElementContainer c, string parent, string texto, string comando, bool activo,
            float x0, float y0, float x1, float y1, int tam = 12)
        {
            Boton(c, parent, texto + (activo ? ": SÍ" : ": NO"), comando, activo,
                x0, y0, x1, y1, tam, ColApagado, ColTexto);
        }

        private void Entrada(CuiElementContainer c, string parent, string texto, string comando, int limite, int tam,
            float x0, float y0, float x1, float y1)
        {
            string caja = Panel(c, parent, ColApagado, x0, y0, x1, y1);
            c.Add(new CuiElement
            {
                Parent = caja,
                Components =
                {
                    new CuiInputFieldComponent
                    {
                        Text = texto,
                        FontSize = tam,
                        Align = TextAnchor.MiddleCenter,
                        Color = ColTexto,
                        CharsLimit = limite,
                        Command = comando,
                        Font = FuenteNegrita
                    },
                    new CuiRectTransformComponent { AnchorMin = "0 0", AnchorMax = "1 1" }
                }
            });
        }

        // Fila de ajuste:  Nombre   [-grande] [-pequeño] [ valor ] [+pequeño] [+grande]   unidad
        private void FilaAjuste(CuiElementContainer c, string parent, string campo, string nombre, string unidad,
            string valor, float grande, float pequeno, float y1)
        {
            float y0 = y1 - 0.08f;

            Etiqueta(c, parent, nombre, 14, ColTexto, TextAnchor.MiddleLeft, 0.04f, y0, 0.27f, y1, true);

            Boton(c, parent, "−" + Num(grande), "arena.ui paso " + campo + " " + Num(-grande), false,
                0.28f, y0, 0.375f, y1, 13);
            Boton(c, parent, "−" + Num(pequeno), "arena.ui paso " + campo + " " + Num(-pequeno), false,
                0.385f, y0, 0.48f, y1, 13);

            Entrada(c, parent, valor, "arena.ui set " + campo, 6, 16, 0.49f, y0, 0.69f, y1);

            Boton(c, parent, "+" + Num(pequeno), "arena.ui paso " + campo + " " + Num(pequeno), false,
                0.70f, y0, 0.795f, y1, 13);
            Boton(c, parent, "+" + Num(grande), "arena.ui paso " + campo + " " + Num(grande), false,
                0.805f, y0, 0.90f, y1, 13);

            Etiqueta(c, parent, unidad, 12, ColSuave, TextAnchor.MiddleLeft, 0.91f, y0, 0.99f, y1);
        }

        private string TextoVivos()
        {
            return "NPC vivos: " + NpcVivos() + " / " + TotalNpc();
        }

        private CuiElement CrearVivos(string texto, bool reemplazar)
        {
            return new CuiElement
            {
                Name = UiVivos,
                Parent = UiCardEstado,
                DestroyUi = reemplazar ? UiVivos : null,
                Components =
                {
                    new CuiTextComponent
                    {
                        Text = texto,
                        FontSize = 16,
                        Align = TextAnchor.MiddleCenter,
                        Color = ColTexto,
                        Font = FuenteNegrita
                    },
                    new CuiRectTransformComponent { AnchorMin = Anc(0.05f, 0.60f), AnchorMax = Anc(0.95f, 0.70f) }
                }
            };
        }

        private string Cortar(string texto, int max)
        {
            return texto.Length <= max ? texto : texto.Substring(0, max - 1) + "…";
        }

        // Refresco de 1 s mientras haya algun panel abierto
        private void AjustarTick()
        {
            if (abiertos.Count > 0)
            {
                if (tickUi == null || tickUi.Destroyed)
                    tickUi = timer.Every(1f, TickUi);
            }
            else if (tickUi != null)
            {
                tickUi.Destroy();
                tickUi = null;
            }
        }

        private void TickUi()
        {
            if (abiertos.Count == 0)
            {
                AjustarTick();
                return;
            }

            string texto = TextoVivos();

            foreach (ulong id in new List<ulong>(abiertos))
            {
                BasePlayer jugador = BasePlayer.FindByID(id);
                if (jugador == null || !jugador.IsConnected)
                {
                    abiertos.Remove(id);
                    ultimoVivos.Remove(id);
                    continue;
                }

                string ultimo;
                if (ultimoVivos.TryGetValue(id, out ultimo) && ultimo == texto) continue;

                ultimoVivos[id] = texto;
                var c = new CuiElementContainer();
                c.Add(CrearVivos(texto, true));
                CuiHelper.AddUi(jugador, c);
            }

            AjustarTick();
        }

        private void MostrarUi(BasePlayer jugador, bool abrir = false)
        {
            // Al refrescar solo se recrea el contenido, en el mismo mensaje que borra el anterior:
            // asi no parpadea y el cursor no se recoloca en cada pulsacion.
            bool yaAbierta = !abrir && abiertos.Contains(jugador.userID);
            if (!yaAbierta) CuiHelper.DestroyUi(jugador, UiFondo);

            var c = new CuiElementContainer();

            if (!yaAbierta)
            {
                c.Add(new CuiPanel
                {
                    Image = { Color = ColFondo },
                    // Offsets a cero a proposito: por defecto CuiPanel usa OffsetMax "1 1" y el panel se salia
                    // de la pantalla, desplazando los cuadros de las esquinas de arriba y de la derecha
                    RectTransform = { AnchorMin = "0 0", AnchorMax = "1 1", OffsetMin = "0 0", OffsetMax = "0 0" },
                    CursorEnabled = true,
                    KeyboardEnabled = true // bloquea movimiento, salto y atajos mientras el panel esta abierto
                }, "Overlay", UiFondo);
                // Capa transparente para los cuadros: se crea aqui, antes que el contenido, y no se recrea nunca,
                // asi el contenido (que si se recrea) siempre queda por encima
                c.Add(new CuiPanel
                {
                    Image = { Color = "0 0 0 0" },
                    RectTransform = { AnchorMin = "0 0", AnchorMax = "1 1", OffsetMin = "0 0", OffsetMax = "0 0" }
                }, UiFondo, UiCapaCajas);
                abiertos.Add(jugador.userID);
            }
            AjustarTick();

            c.Add(new CuiElement
            {
                Name = UiContenido,
                Parent = UiFondo,
                DestroyUi = yaAbierta ? UiContenido : null,
                Components =
                {
                    new CuiImageComponent { Color = ColPanel },
                    new CuiRectTransformComponent { AnchorMin = "0.12 0.08", AnchorMax = "0.88 0.92", OffsetMin = "0 0", OffsetMax = "0 0" }
                }
            });
            string main = UiContenido;

            // ---------- Cabecera ----------
            string cab = Panel(c, main, ColNaranja, 0f, 0.9f, 1f, 1f);
            Etiqueta(c, cab, "Arena", 30, ColBlanco, TextAnchor.LowerLeft, 0.025f, 0.38f, 0.5f, 1f, true);
            Etiqueta(c, cab, "NPC con aspecto de jugador para practicar puntería  ·  Hecho por SCR98", 12, ColBlancoSuave,
                TextAnchor.UpperLeft, 0.027f, 0.0f, 0.7f, 0.4f);

            Boton(c, cab, "ACTUALIZAR", "arena.ui refrescar", false, 0.74f, 0.27f, 0.86f, 0.73f, 12, ColBlanco, ColNaranjaOsc);
            Boton(c, cab, "CERRAR", "arena.ui cerrar", false, 0.875f, 0.27f, 0.975f, 0.73f, 12, ColBlanco, ColNaranjaOsc);

            // ---------- Tarjeta ESTADO ----------
            string estado = Panel(c, main, ColTarjeta, 0.02f, 0.38f, 0.40f, 0.87f, UiCardEstado);
            Etiqueta(c, estado, "ESTADO", 13, ColNaranja, TextAnchor.MiddleLeft, 0.05f, 0.90f, 0.95f, 0.98f, true);
            Etiqueta(c, estado, arenaActiva ? "ACTIVA" : "DETENIDA", 34, arenaActiva ? ColNaranjaOsc : ColSuave,
                TextAnchor.MiddleCenter, 0.05f, 0.72f, 0.95f, 0.90f, true);

            string textoVivos = TextoVivos();
            ultimoVivos[jugador.userID] = textoVivos;
            c.Add(CrearVivos(textoVivos, false));

            Etiqueta(c, estado, "Los NPC se reparten en anillos a tu alrededor", 11, ColSuave,
                TextAnchor.MiddleCenter, 0.05f, 0.50f, 0.95f, 0.58f);

            Boton(c, estado, "INICIAR ARENA", "arena.ui iniciar", !arenaActiva, 0.05f, 0.29f, 0.95f, 0.47f, 15);
            Boton(c, estado, "DETENER ARENA", "arena.ui detener", arenaActiva, 0.05f, 0.08f, 0.95f, 0.26f, 15);

            // ---------- Tarjeta AJUSTES ----------
            string ajustes = Panel(c, main, ColTarjeta, 0.41f, 0.38f, 0.98f, 0.87f);
            Etiqueta(c, ajustes, "AJUSTES", 13, ColNaranja, TextAnchor.MiddleLeft, 0.04f, 0.90f, 0.3f, 0.98f, true);
            Etiqueta(c, ajustes, "Escribe un valor y pulsa Enter", 11, ColSuave, TextAnchor.MiddleRight,
                0.3f, 0.90f, 0.96f, 0.98f);

            FilaAjuste(c, ajustes, "quietos", "Quietos", "NPC", config.CantQuietos.ToString(Inv), 10f, 1f, 0.875f);
            FilaAjuste(c, ajustes, "correr", "Corriendo", "NPC", config.CantCorriendo.ToString(Inv), 10f, 1f, 0.790f);
            FilaAjuste(c, ajustes, "caminar", "Caminando", "NPC", config.CantCaminando.ToString(Inv), 10f, 1f, 0.705f);
            FilaAjuste(c, ajustes, "mini", "Mini 1 persona", "minis", config.CantMinis.ToString(Inv), 5f, 1f, 0.620f);
            FilaAjuste(c, ajustes, "minidoble", "Mini 2 personas", "minis", config.CantMinisDobles.ToString(Inv), 5f, 1f, 0.535f);
            FilaAjuste(c, ajustes, "radio", "Radio de la arena", "m", Num(config.Radius), 50f, 10f, 0.450f);
            FilaAjuste(c, ajustes, "distancia", "Distancia mínima", "m", Num(config.MinSpawnDistance), 25f, 5f, 0.365f);
            FilaAjuste(c, ajustes, "anillos", "Anillos para repartir", "anillos", config.Rings.ToString(Inv), 5f, 1f, 0.280f);
            FilaAjuste(c, ajustes, "reaparicion", "Reaparición", "s", Num(config.RespawnSeconds), 5f, 1f, 0.195f);

            Interruptor(c, ajustes, "Munición infinita", "arena.ui municion", config.InfinitePlayerAmmo,
                0.03f, 0.01f, 0.21f, 0.09f, 10);
            Interruptor(c, ajustes, "Sin desgaste", "arena.ui desgaste", config.NoWeaponWear,
                0.22f, 0.01f, 0.40f, 0.09f, 10);
            Interruptor(c, ajustes, "Yo inmortal", "arena.ui inmortal", config.PlayerImmortal,
                0.41f, 0.01f, 0.59f, 0.09f, 10);
            Interruptor(c, ajustes, "Bots inmortales", "arena.ui botsinmortales", config.BotsImmortal,
                0.60f, 0.01f, 0.78f, 0.09f, 10);
            Interruptor(c, ajustes, "Aparecen a la vista", "arena.ui visible", config.SpawnVisible,
                0.79f, 0.01f, 0.97f, 0.09f, 10);

            // ---------- Tarjeta CONJUNTOS DE ROPA ----------
            string ropa = Panel(c, main, ColTarjeta, 0.02f, 0.03f, 0.56f, 0.36f);
            Etiqueta(c, ropa, "CONJUNTOS DE ROPA", 13, ColNaranja, TextAnchor.MiddleLeft, 0.02f, 0.88f, 0.4f, 0.98f, true);
            Etiqueta(c, ropa, "Cada NPC se viste con uno al azar", 11, ColSuave, TextAnchor.MiddleRight,
                0.4f, 0.88f, 0.98f, 0.98f);

            Etiqueta(c, ropa, "Ponte la ropa que quieras y guárdala:", 12, ColTexto, TextAnchor.MiddleLeft,
                0.02f, 0.68f, 0.40f, 0.84f, true);
            Etiqueta(c, ropa, "Nombre (opcional) y Enter para guardar", 11, ColSuave, TextAnchor.MiddleLeft,
                0.02f, 0.56f, 0.40f, 0.68f);
            Entrada(c, ropa, "", "arena.ui guardar", 24, 14, 0.02f, 0.38f, 0.40f, 0.55f);
            Boton(c, ropa, "GUARDAR ROPA ACTUAL", "arena.ui guardar", false, 0.02f, 0.14f, 0.40f, 0.34f, 13);

            var nombres = NombresConjuntos();
            if (nombres.Count == 0)
            {
                Etiqueta(c, ropa, "Sin conjuntos guardados: los NPC llevarán ropa básica", 12, ColSuave,
                    TextAnchor.MiddleCenter, 0.43f, 0.10f, 0.98f, 0.84f);
            }
            else
            {
                int mostrar = Mathf.Min(nombres.Count, 8);
                for (int i = 0; i < mostrar; i++)
                {
                    int fila = i / 2;
                    int col = i % 2;
                    float x0 = 0.43f + col * 0.28f;
                    float y1 = 0.84f - fila * 0.19f;
                    float y0 = y1 - 0.16f;

                    string chip = Panel(c, ropa, ColApagado, x0, y0, x0 + 0.265f, y1);
                    Etiqueta(c, chip, Cortar(nombres[i], 16), 12, ColTexto, TextAnchor.MiddleLeft,
                        0.05f, 0f, 0.78f, 1f, true);
                    Boton(c, chip, "X", "arena.ui borrar " + i, false, 0.80f, 0.12f, 0.96f, 0.88f, 12);
                }

                if (nombres.Count > mostrar)
                    Etiqueta(c, ropa, "+" + (nombres.Count - mostrar) + " más", 11, ColSuave, TextAnchor.MiddleRight,
                        0.80f, 0.02f, 0.98f, 0.10f);
            }

            // ---------- Tarjeta CUADROS DE DISTANCIA Y VIDA ----------
            bool moviendoVida;
            mueveVida.TryGetValue(jugador.userID, out moviendoVida);

            string marc = Panel(c, main, ColTarjeta, 0.57f, 0.03f, 0.98f, 0.36f);
            Etiqueta(c, marc, "DISTANCIA Y VIDA", 13, ColNaranja, TextAnchor.MiddleCenter, 0.03f, 0.88f, 0.97f, 0.98f, true);
            Interruptor(c, marc, "Distancia", "arena.ui marcador", config.ShowHitDistance, 0.04f, 0.74f, 0.46f, 0.86f, 12);
            Interruptor(c, marc, config.BotsImmortal ? "Vida*" : "Vida", "arena.ui vida", config.ShowHealth,
                0.04f, 0.60f, 0.46f, 0.72f, 12);
            Interruptor(c, marc, "Vida en fondo", "arena.ui vidafondo", config.HealthColorBackground,
                0.04f, 0.46f, 0.46f, 0.58f, 10);
            Etiqueta(c, marc, config.BotsImmortal ? "* Vida oculta: bots inmortales" : "Elige cuál mover y pulsa un sitio",
                9, ColSuave, TextAnchor.MiddleCenter, 0.03f, 0.35f, 0.47f, 0.45f);
            Boton(c, marc, "MOVER DISTANCIA", "arena.ui mover d", !moviendoVida, 0.04f, 0.19f, 0.46f, 0.33f, 11);
            Boton(c, marc, "MOVER VIDA", "arena.ui mover v", moviendoVida, 0.04f, 0.04f, 0.46f, 0.17f, 11);

            // Pantalla en miniatura: 12 sitios (3 por esquina). Se pulsa donde quieres el cuadro elegido
            string pantalla = Panel(c, marc, ColApagado, 0.51f, 0.05f, 0.97f, 0.86f);
            Etiqueta(c, pantalla, "Tu pantalla", 10, ColSuave, TextAnchor.MiddleCenter, 0.26f, 0.38f, 0.74f, 0.62f);

            int posElegido = CajaActiva(moviendoVida) ? PosCaja(moviendoVida) : -1;
            int posOtro = CajaActiva(!moviendoVida) ? PosCaja(!moviendoVida) : -1;
            string nombreElegido = moviendoVida ? "VIDA" : "DIST";
            string nombreOtro = moviendoVida ? "DIST" : "VIDA";

            for (int pos = 0; pos < 12; pos++)
            {
                int col, fila;
                CeldaCaja(pos, out col, out fila);

                float cx0 = col * 0.25f + 0.012f;
                float cx1 = (col + 1) * 0.25f - 0.012f;
                float cy1 = 1f - fila * 0.25f - 0.012f;
                float cy0 = 1f - (fila + 1) * 0.25f + 0.012f;
                string cmd = "arena.ui caja " + pos;

                if (pos == posElegido)
                    Boton(c, pantalla, nombreElegido, cmd, true, cx0, cy0, cx1, cy1, 10);
                else if (pos == posOtro)
                    Boton(c, pantalla, nombreOtro, cmd, false, cx0, cy0, cx1, cy1, 10, ColBlanco, ColTexto);
                else
                    Boton(c, pantalla, "", cmd, false, cx0, cy0, cx1, cy1, 10);
            }

            CuiHelper.AddUi(jugador, c);
        }

        // Columna y fila (0-3, fila 0 = arriba) de cada sitio en la pantalla en miniatura
        private static void CeldaCaja(int pos, out int col, out int fila)
        {
            int esquina = pos / 3;
            int opcion = pos % 3;
            bool derecha = esquina == 1 || esquina == 2;
            bool abajo = esquina == 2 || esquina == 3;

            col = derecha ? 3 : 0;
            fila = abajo ? 3 : 0;

            if (opcion == 1) col += derecha ? -1 : 1;     // al lado, hacia dentro
            else if (opcion == 2) fila += abajo ? -1 : 1; // debajo/encima, hacia dentro
        }

        #endregion
        #region Parche IsBot

        // Igual que HumanNPC: el juego solo registra bien en la red a los jugadores sin conexion
        // si los considera bots. Los bots de la arena usan ids de este rango.
        private const ulong IdBotBase = 76561198500000000UL;
        private const ulong IdBotTope = 76561198600000000UL;

        [Oxide.Core.Plugins.AutoPatch]
        [HarmonyLib.HarmonyPatch(typeof(BasePlayer), "get_IsBot")]
        internal class ParcheIsBot
        {
            [HarmonyLib.HarmonyPrefix]
            internal static bool Prefix(BasePlayer __instance, ref bool __result)
            {
                if ((object)__instance == null) return true;

                ulong id = __instance.userID;
                if (id < IdBotBase || id >= IdBotTope) return true;

                __result = true;
                return false;
            }
        }

        #endregion
    }
}