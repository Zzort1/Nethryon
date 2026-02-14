using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Riviana.Client.Players;
using UnityEngine;
using UnityEngine.Networking;

[DefaultExecutionOrder(-5000)]
public sealed class ServerApi : MonoBehaviour
{
    public static ServerApi I { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        I = null;
    }

    public enum AuthKind
    {
        Player, // player JWT
        Server  // server/service token
    }

    [Header("HTTP")]
    [SerializeField] private string baseUrl = "http://localhost:8080";
    [SerializeField] private float timeoutSeconds = 8f;

    [Header("Auth (debug view)")]
    [SerializeField] private string playerBearerToken = ""; // player JWT

    [SerializeField] private string playerRefreshToken = ""; // player refresh token for JWT
    [SerializeField] private string serverBearerToken = ""; // service token (static)

    // Namespacing for PlayerPrefs (multi-instance dev)
    private string _profile = "";

    // Cached runtime intent (from args)
    private bool _argClient;
    private bool _argHost;
    private bool _argServer;

    // Public “typed” clients
    public ApiClient Player { get; private set; }
    public ApiClient Server { get; private set; }

    // ✅ Dedicated server should NEVER send player JWTs (even if caller passes an override).
    private bool IsDedicatedServer => _argServer && !_argHost && !_argClient && Application.isBatchMode;


    // Back-compat: existing call-sites keep working and use PLAYER auth by default
    public IEnumerator GetCharacter(string id, Action<CharacterDto> ok, Action<string> fail) => Player.GetCharacter(id, ok, fail);
    public IEnumerator PostPose(string charId, PoseDto pose, Action ok, Action<string> fail) => Player.PostPose(charId, pose, ok, fail);
    public IEnumerator GetCorpse(string charId, Action<CorpseDto> ok, Action<string> fail) => Player.GetCorpse(charId, ok, fail);
    public IEnumerator PostCorpse(string charId, CorpseDto dto, Action ok, Action<string> fail) => Player.PostCorpse(charId, dto, ok, fail);
    public IEnumerator DeleteCorpse(string charId, Action ok, Action<string> fail) => Player.DeleteCorpse(charId, ok, fail);
    public IEnumerator GetCamera(string charId, Action<CameraStateDto> ok, Action<string> fail) => Player.GetCamera(charId, ok, fail);
    public IEnumerator PostCamera(string charId, CameraStateDto dto, Action ok, Action<string> fail) => Player.PostCamera(charId, dto, ok, fail);
    public IEnumerator GetProgressView(string charId, Action<ProgressView> ok, Action<string> fail) => Player.GetProgressView(charId, ok, fail);
    public IEnumerator PostProgress(string characterId, ProgressDto dto, Action ok, Action<string> fail) => Player.PostProgress(characterId, dto, ok, fail);
    public IEnumerator PostProgressAward(string characterId, AwardXpDto body, Action<ProgressView> onSuccess, Action<string> onError)
        => Player.PostProgressAward(characterId, body, onSuccess, onError);
    public IEnumerator PostProgressFlush(string characterId, ProgressFlushDto body, Action<ProgressView> onSuccess, Action<string> onError)
        => Server.PostProgressFlush(characterId, body, onSuccess, onError);
    public IEnumerator GetMyIgnores(Action<IgnoredCharactersResponse> ok, Action<string> fail)
        => Player.GetMyIgnores(ok, fail);
    public IEnumerator PostIgnoreCharacter(IgnoreCharacterRequest request, Action ok, Action<string> fail)
        => Player.PostIgnoreCharacter(request, ok, fail);
    public IEnumerator DeleteIgnoreCharacter(IgnoreCharacterRequest request, Action ok, Action<string> fail)
        => Player.DeleteIgnoreCharacter(request, ok, fail);
    public IEnumerator Login(string username, string password, Action onSuccess, Action<string> onError) => Player.Login(username, password, onSuccess, onError);
    public IEnumerator GetMyCharacters(Action<List<CharacterSummary>> ok, Action<string> fail) => Player.GetMyCharacters(ok, fail);
    public IEnumerator Register(string username, string email, string password, Action onOk, Action<string> onErr) => Player.Register(username, email, password, onOk, onErr);
    public IEnumerator CreateCharacter(string name, Action<CharacterSummary> ok, Action<string> err) => Player.CreateCharacter(name, ok, err);
    public IEnumerator GetEffectiveStats(string charId, Action<EffectiveStatsView> ok, Action<string> fail) => Player.GetEffectiveStats(charId, ok, fail);
    public IEnumerator GetSnapshot(string charId, Action<CharacterSnapshotDto> ok, Action<string> fail) => Player.GetSnapshot(charId, ok, fail);
    public IEnumerator PostChatAudit(ChatAuditDto dto, Action ok, Action<string> fail) => Server.PostChatAudit(dto, ok, fail);

    // ===== Inventory + Wallet (new) =====
    public IEnumerator GetWallet(string charId, Action<List<WalletBalanceDto>> ok, Action<string> fail)
        => Player.GetWallet(charId, ok, fail);
    public IEnumerator GetInventoryPage(string charId, string containerCode, long? afterPositionId, int limit,
        Action<InventoryPageDto> ok, Action<string> fail)
        => Player.GetInventoryPage(charId, containerCode, afterPositionId, limit, ok, fail);
    public IEnumerator InventoryConsume(string charId, InventoryConsumeRequest body, Action ok, Action<string> fail)
        => Player.InventoryConsume(charId, body, ok, fail);

    // Server/service-only mutations (require serverBearerToken when called from Unity)
    public IEnumerator WalletAdd(string charId, WalletMutationRequest body, Action ok, Action<string> fail)
        => Server.WalletAdd(charId, body, ok, fail);
    public IEnumerator WalletSpend(string charId, WalletMutationRequest body, Action ok, Action<string> fail)
        => Server.WalletSpend(charId, body, ok, fail);
    public IEnumerator InventoryLoot(string charId, InventoryLootRequest body, Action ok, Action<string> fail)
        => Server.InventoryLoot(charId, body, ok, fail);

    private void Awake()
    {

        Debug.Log($"[ServerApi] Awake ENTER instanceId={GetInstanceID()} scene={gameObject.scene.name}");

        if (I && I != this)
        {
            Debug.LogWarning($"[ServerApi] Awake DUPLICATE -> destroying instanceId={GetInstanceID()} (keeper instanceId={I.GetInstanceID()}) scene={gameObject.scene.name}");
            Destroy(gameObject); return;
        }
        I = this;
        DontDestroyOnLoad(gameObject);

        Debug.Log($"[ServerApi] Awake KEEP instanceId={GetInstanceID()} scene={gameObject.scene.name}");

        var args = Environment.GetCommandLineArgs();

        _argClient = HasArg(args, "-client");
        _argHost = HasArg(args, "-host");
        _argServer = HasArg(args, "-server");

#if UNITY_SERVER
        _argServer = true;
#endif

        // Default role if none specified (match bootstrap intent)
        if (!_argClient && !_argHost && !_argServer)
        {
#if UNITY_SERVER || DEDICATED_SERVER
            _argServer = true;
#elif UNITY_EDITOR
            _argHost = true;
#else
        _argClient = true;
#endif
        }

#if UNITY_EDITOR
        // Safety: In the Editor, never treat as Dedicated Server unless batchmode + explicit -server.
        // (Prevents SERVER auth being used for player endpoints like /me/characters.)
        if (!Application.isBatchMode && _argServer && !_argHost && !_argClient)
        {
            Debug.LogWarning("[ServerApi] Editor: server flag detected but not batchmode. Forcing HOST semantics (no dedicated server auth).");
            _argServer = false;
            _argHost = true;
        }
#endif

        // Ensure HOST wins over SERVER if both end up true somehow
        if (_argHost)
        {
            _argClient = false;
            _argServer = false;
        }
        else if (_argClient)
        {
            _argServer = false;
        }

        baseUrl = ArgOr(baseUrl, args, "-api").TrimEnd('/');
        _profile = ArgOr("", args, "-profile").Trim();

        var playerTokenArg = ArgOr("", args, "-apitoken");
        var serverTokenArg = ArgOr("", args, "-serverapitoken");

        // Restore persisted player auth only when not dedicated server
        if (!IsDedicatedServer)
            RestorePlayerAuthFromPrefs();


        if (!string.IsNullOrWhiteSpace(playerTokenArg))
        {
            playerBearerToken = playerTokenArg;
            GameSession.AccessToken = playerTokenArg;
        }

        // Prefer explicit arg, else allow PlayerPrefs for editor convenience
        if (!string.IsNullOrWhiteSpace(serverTokenArg))
        {
            serverBearerToken = serverTokenArg;

            PlayerPrefs.SetString(PrefKey("serverToken"), serverBearerToken);
            PlayerPrefs.Save();
        }
        else
        {
            var savedServerToken = PlayerPrefs.GetString(PrefKey("serverToken"), "");
            if (!string.IsNullOrWhiteSpace(savedServerToken))
                serverBearerToken = savedServerToken;
        }

        if (!IsDedicatedServer && !string.IsNullOrWhiteSpace(playerBearerToken) && !string.IsNullOrWhiteSpace(playerRefreshToken))
        {
            StartAutoRefresh();
        }

        if ((IsDedicatedServer || _argHost) && string.IsNullOrWhiteSpace(serverBearerToken))
            Debug.LogWarning("[ServerApi] Running with SERVER authority but no server token set. Server-authoritative endpoints will 403.");

        Player = new ApiClient(this, AuthKind.Player);
        Server = new ApiClient(this, AuthKind.Server);

        Debug.Log($"[ServerApi] baseUrl={baseUrl} profile='{_profile}' flags: client={_argClient} host={_argHost} server={_argServer} " +
                  $"playerToken={(string.IsNullOrEmpty(playerBearerToken) ? "<empty>" : $"len={playerBearerToken.Length}")} " +
                  $"serverToken={(string.IsNullOrEmpty(serverBearerToken) ? "<empty>" : $"len={serverBearerToken.Length}")} " +
                  $"dedicated={IsDedicatedServer} batchMode={Application.isBatchMode}");
    }



    private void RestorePlayerAuthFromPrefs()
    {
        var savedToken = PlayerPrefs.GetString(PrefKey("token"), "");
        if (!string.IsNullOrEmpty(savedToken))
        {
            playerBearerToken = savedToken;
            GameSession.AccessToken = savedToken;
        }

        var savedRefresh = PlayerPrefs.GetString(PrefKey("refreshToken"), "");
        if (!string.IsNullOrEmpty(savedRefresh))
        {
            playerRefreshToken = savedRefresh;
            GameSession.RefreshToken = savedRefresh;
        }

        var savedAccountId = PlayerPrefs.GetString(PrefKey("accountId"), "");
        if (!string.IsNullOrEmpty(savedAccountId))
            GameSession.AccountId = savedAccountId;

        var savedUsername = PlayerPrefs.GetString(PrefKey("username"), "");
        if (!string.IsNullOrEmpty(savedUsername))
            GameSession.Username = savedUsername;
    }


    private void SavePlayerAuthToPrefs(string token, string refreshToken, string accountId, string username)
    {
        PlayerPrefs.SetString(PrefKey("token"), token ?? "");
        PlayerPrefs.SetString(PrefKey("refreshToken"), refreshToken ?? "");
        PlayerPrefs.SetString(PrefKey("accountId"), accountId ?? "");
        PlayerPrefs.SetString(PrefKey("username"), username ?? "");
        PlayerPrefs.Save();
    }

    private string PrefKey(string suffix)
        => string.IsNullOrWhiteSpace(_profile) ? $"auth.{suffix}" : $"auth.{_profile}.{suffix}";

    private static bool HasArg(string[] args, string flag)
    {
        for (int i = 0; i < args.Length; i++)
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static string ArgOr(string def, string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        return def ?? "";
    }

    private void ApplyAuth(UnityWebRequest req, AuthKind kind, string overrideBearer = null)
    {
        // ✅ IMPORTANT: Dedicated server must ALWAYS use the service token.
        // This prevents "Not your character" when the server loads/updates multiple players.
        if (IsDedicatedServer)
        {
            if (!string.IsNullOrEmpty(serverBearerToken))
            {
                req.SetRequestHeader("Authorization", "Bearer " + serverBearerToken);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                //Debug.Log($"[ServerApi] (dedicated) auth=SERVER tokenLen={serverBearerToken.Length} url={req.url}");
#endif
            }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            else
            {
                //Debug.LogWarning($"[ServerApi] (dedicated) Missing serverBearerToken. url={req.url}");
            }
#endif
            return;
        }

        // Host/client: allow per-request override (eg: GetCharacterWithToken)
        if (!string.IsNullOrEmpty(overrideBearer))
        {
            req.SetRequestHeader("Authorization", "Bearer " + overrideBearer);
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            //Debug.Log($"[ServerApi] auth=OVERRIDE tokenLen={overrideBearer.Length} url={req.url}");
#endif
            return;
        }

        var token = (kind == AuthKind.Server) ? serverBearerToken : playerBearerToken;

        // ✅ Fallback: if playerBearerToken wasn’t set but GameSession has it, use that
        if (kind == AuthKind.Player && string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(GameSession.AccessToken))
        {
            token = GameSession.AccessToken;
        }

        // Debug.Log($"[AuthHdr] kind={kind} dedicated={IsDedicatedServer} " +
        //     $"playerLen={(playerBearerToken?.Length ?? 0)} sessionLen={(GameSession.AccessToken?.Length ?? 0)} " +
        //     $"chosenLen={(token?.Length ?? 0)} url={req.url}");

        if (!string.IsNullOrEmpty(token))
        {
            req.SetRequestHeader("Authorization", "Bearer " + token);
        }

        //         if (!string.IsNullOrEmpty(token))
        //         {
        //             req.SetRequestHeader("Authorization", "Bearer " + token);
        // #if UNITY_EDITOR || DEVELOPMENT_BUILD
        //             //Debug.Log($"[ServerApi] auth={kind} tokenLen={token.Length} url={req.url}");
        // #endif
        //         }
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        else
        {
            //Debug.LogWarning($"[ServerApi] Missing token for kind={kind}. url={req.url}");
        }
#endif
    }

    private UnityWebRequest BuildGet(string url, AuthKind kind, string overrideBearer = null)
    {
        var req = UnityWebRequest.Get(url);
        req.timeout = Mathf.CeilToInt(timeoutSeconds);
        ApplyAuth(req, kind, overrideBearer);
        return req;
    }

    private UnityWebRequest BuildDelete(string url, AuthKind kind, string overrideBearer = null)
    {
        var req = UnityWebRequest.Delete(url);
        req.timeout = Mathf.CeilToInt(timeoutSeconds);
        ApplyAuth(req, kind, overrideBearer);
        return req;
    }

    private UnityWebRequest BuildPostJson(string url, string json, AuthKind kind, string overrideBearer = null)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var req = new UnityWebRequest(url, "POST");
        req.timeout = Mathf.CeilToInt(timeoutSeconds);
        req.uploadHandler = new UploadHandlerRaw(body);
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        ApplyAuth(req, kind, overrideBearer);
        return req;
    }

    private UnityWebRequest BuildDeleteJson(string url, string json, AuthKind kind, string overrideBearer = null)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var req = new UnityWebRequest(url, "DELETE");
        req.timeout = Mathf.CeilToInt(timeoutSeconds);
        req.uploadHandler = new UploadHandlerRaw(body);
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        ApplyAuth(req, kind, overrideBearer);
        return req;
    }

    // ===== Optional legacy helper (used by older call-sites like PlayerPersistence) =====
    // Note: on dedicated server this override is intentionally ignored and serverBearerToken is used.
    public IEnumerator GetCharacterWithToken(string id, string jwtToken, Action<CharacterDto> ok, Action<string> fail)
        => GetCharacter_Internal(id, AuthKind.Player, jwtToken, ok, fail);

    // ===================== Public “client wrappers” =====================

    public sealed class ApiClient
    {
        private readonly ServerApi _api;
        private readonly AuthKind _kind;

        internal ApiClient(ServerApi api, AuthKind kind)
        {
            _api = api;
            _kind = kind;
        }

        public IEnumerator GetCharacter(string id, Action<CharacterDto> ok, Action<string> fail)
            => _api.GetCharacter_Internal(id, _kind, null, ok, fail);

        public IEnumerator PostPose(string charId, PoseDto pose, Action ok, Action<string> fail)
            => _api.PostPose_Internal(charId, pose, _kind, ok, fail);

        public IEnumerator GetCorpse(string charId, Action<CorpseDto> ok, Action<string> fail)
            => _api.GetCorpse_Internal(charId, _kind, ok, fail);

        public IEnumerator PostCorpse(string charId, CorpseDto dto, Action ok, Action<string> fail)
            => _api.PostCorpse_Internal(charId, dto, _kind, ok, fail);

        public IEnumerator DeleteCorpse(string charId, Action ok, Action<string> fail)
            => _api.DeleteCorpse_Internal(charId, _kind, ok, fail);

        public IEnumerator GetCamera(string charId, Action<CameraStateDto> ok, Action<string> fail)
            => _api.GetCamera_Internal(charId, _kind, ok, fail);

        public IEnumerator PostCamera(string charId, CameraStateDto dto, Action ok, Action<string> fail)
            => _api.PostCamera_Internal(charId, dto, _kind, ok, fail);

        public IEnumerator GetProgressView(string charId, Action<ProgressView> ok, Action<string> fail)
            => _api.GetProgressView_Internal(charId, _kind, ok, fail);

        public IEnumerator PostProgress(string characterId, ProgressDto dto, Action ok, Action<string> fail)
            => _api.PostProgress_Internal(characterId, dto, _kind, ok, fail);

        public IEnumerator PostProgressAward(string characterId, AwardXpDto body, Action<ProgressView> onSuccess, Action<string> onError)
            => _api.PostProgressAward_Internal(characterId, body, _kind, onSuccess, onError);

        public IEnumerator PostProgressFlush(string characterId, ProgressFlushDto body, Action<ProgressView> onSuccess, Action<string> onError)
            => _api.PostProgressFlush_Internal(characterId, body, _kind, onSuccess, onError);

        public IEnumerator GetMyIgnores(Action<IgnoredCharactersResponse> ok, Action<string> fail)
            => _api.GetMyIgnores_Internal(_kind, ok, fail);

        public IEnumerator PostIgnoreCharacter(IgnoreCharacterRequest request, Action ok, Action<string> fail)
            => _api.PostIgnoreCharacter_Internal(request, _kind, ok, fail);

        public IEnumerator DeleteIgnoreCharacter(IgnoreCharacterRequest request, Action ok, Action<string> fail)
            => _api.DeleteIgnoreCharacter_Internal(request, _kind, ok, fail);

        public IEnumerator Login(string username, string password, Action onSuccess, Action<string> onError)
            => _api.Login_Internal(username, password, onSuccess, onError);

        public IEnumerator GetMyCharacters(Action<List<CharacterSummary>> ok, Action<string> fail)
            => _api.GetMyCharacters_Internal(_kind, ok, fail);

        public IEnumerator Register(string username, string email, string password, Action onOk, Action<string> onErr)
            => _api.Register_Internal(username, email, password, onOk, onErr);

        public IEnumerator CreateCharacter(string name, Action<CharacterSummary> ok, Action<string> err)
            => _api.CreateCharacter_Internal(name, _kind, ok, err);

        public IEnumerator GetEffectiveStats(string charId, Action<EffectiveStatsView> ok, Action<string> fail)
            => _api.GetEffectiveStats_Internal(charId, _kind, ok, fail);

        public IEnumerator GetSnapshot(string charId, Action<CharacterSnapshotDto> ok, Action<string> fail)
            => _api.GetSnapshot_Internal(charId, _kind, ok, fail);

        public IEnumerator PostChatAudit(ChatAuditDto dto, Action ok, Action<string> fail)
            => _api.PostChatAudit_Internal(dto, _kind, ok, fail);

        // ===== Inventory + Wallet =====

        public IEnumerator GetWallet(string charId, Action<List<WalletBalanceDto>> ok, Action<string> fail)
            => _api.GetWallet_Internal(charId, _kind, ok, fail);

        public IEnumerator GetInventoryPage(string charId, string containerCode, long? afterPositionId, int limit,
            Action<InventoryPageDto> ok, Action<string> fail)
            => _api.GetInventoryPage_Internal(charId, containerCode, afterPositionId, limit, _kind, ok, fail);

        public IEnumerator InventoryConsume(string charId, InventoryConsumeRequest body, Action ok, Action<string> fail)
            => _api.InventoryConsume_Internal(charId, body, _kind, ok, fail);

        public IEnumerator WalletAdd(string charId, WalletMutationRequest body, Action ok, Action<string> fail)
            => _api.WalletAdd_Internal(charId, body, _kind, ok, fail);

        public IEnumerator WalletSpend(string charId, WalletMutationRequest body, Action ok, Action<string> fail)
            => _api.WalletSpend_Internal(charId, body, _kind, ok, fail);

        public IEnumerator InventoryLoot(string charId, InventoryLootRequest body, Action ok, Action<string> fail)
            => _api.InventoryLoot_Internal(charId, body, _kind, ok, fail);

        // ---------- World Drops (Ground Loot) ----------

        /// <summary>
        /// SERVICE-only: roll loot + create ground drops for the killer.
        /// </summary>
        public IEnumerator SpawnWorldDrops(
            string worldId, SpawnWorldDropsRequestDto body,
            Action<SpawnWorldDropsResponseDto> ok, Action<string> fail)
            => _api.SpawnWorldDrops_Internal(worldId, body, _kind, ok, fail);

        /// <summary>
        /// PLAYER: list this character's nearby drops in a radius.
        /// </summary>
        // public IEnumerator GetWorldDrops(string worldId, string characterId, float x, float y, float z, float radius, Action<WorldDropListDto> ok, Action<string> fail)
        //     => _api.GetWorldDrops_Internal(worldId, characterId, x, y, z, radius, _kind, ok, fail);

        public IEnumerator GetWorldDrops(
            string worldId, string characterId, float x, float y, float z, float radius,
            Action<WorldDropListDto> ok, Action<string> fail)
            => _api.GetWorldDrops_Internal(worldId, characterId, x, y, z, radius, _kind, ok, fail);

        /// <summary>
        /// PLAYER: loot a drop (loot-all).
        /// </summary>
        public IEnumerator LootWorldDrop(string dropId, LootWorldDropRequestDto body, Action ok, Action<string> fail)
            => _api.LootWorldDrop_Internal(dropId, body, _kind, ok, fail);

        /// <summary>
        /// PLAYER: persist a world's drop transform after physics settles/moves.
        /// </summary>
        public IEnumerator UpdateWorldDropTransform(string dropId, UpdateWorldDropTransformRequestDto body, Action ok, Action<string> fail)
            => _api.UpdateWorldDropTransform_Internal(dropId, body, _kind, ok, fail);

    }

    // ===================== DTOs (match Spring JSON) =====================

    [Serializable]
    public class CharacterDto
    {
        public string characterId;
        public string accountId;
        public string name;
        public int level;
        public int xp;
        public string scene;
        public float posX, posY, posZ;
        public float yawDegrees;
        public float hpMult = 1f, atkMult = 1f, defMult = 1f;
        public int hpCurrent;
    }

    [Serializable]
    public class PoseDto
    {
        public string scene;
        public float posX, posY, posZ;
        public float yawDegrees;
        public int level;
        public int hpCurrent;
    }

    [Serializable]
    public class CorpseDto
    {
        public string scene;
        public float posX, posY, posZ;
        public float rotX, rotY, rotZ, rotW;
        public float poseNormalized = 1f;
    }

    [Serializable]
    public class CameraStateDto
    {
        public float posX, posY, posZ;
        public float rotX, rotY, rotZ, rotW;
        public float fov;
    }

    [Serializable] public class ProgressDto { public int level; public int xp; }
    [Serializable] public class ProgressView { public int level; public int xp; public int xpToNext; }
    [Serializable] public class AwardXpDto { public int amount; public int enemyLevel; public bool elite; }
    [Serializable]
    public class AwardEventDto
    {
        public long sequence;
        public int baseAmount;
        public int enemyLevel;
        public bool elite;
        public int awardedXp;
        public long awardedAtUnixMs;
    }

    [Serializable]
    public class ProgressFlushDto
    {
        public string sessionId;
        public long sequenceFrom;
        public long sequenceTo;
        public int level;
        public int xp;
        public int xpToNext;
        public int absoluteXp;
        public AwardEventDto[] awards;
    }

    [Serializable] public class LoginRequest { public string username; public string password; }

    [Serializable]
    public class LoginResponse
    {
        public string accessToken;
        public string refreshToken;
        public long accessExpiresInSeconds;
        public string accountId;
        public string username;
    }

    [Serializable]
    public class CharacterSummary
    {
        public string characterId;
        public string name;
        public int level;
        public int xp;
        public string scene;
    }

    [Serializable] private class CharacterSummaryList { public CharacterSummary[] items; }

    [Serializable] public class EffectiveStatsView { public int maxHp; public int hpCurrent; }

    [Serializable] public class BaseStatsDto { public int str, agi, intel, vitality; }
    [Serializable] public class DerivedTuningDto { public float baseHpPerVit, baseResource, baseCritChance, baseAttackSpeed; }
    [Serializable] public class OffenceDto { public float rangedPower, spellPower, critChance, critDamageMultiplier; }
    [Serializable] public class DefenceDto { public float armor, resilience; }

    [Serializable]
    public class CharacterSnapshotDto
    {
        public int level, xp, xpToNext;
        public BaseStatsDto baseStats;
        public DerivedTuningDto derived;
        public OffenceDto offence;
        public DefenceDto defence;
        public int maxHp, hpCurrent;
    }

    [Serializable]
    public class ChatAuditDto
    {
        public string accountId;
        public string characterId;
        public string characterName;
        public string message;
        public string channel;
        public string scene;
        public long sentAtUnix;
        public string targetCharacterId; // Whispers: recipient-char-uuid
        public string targetCharacterName; // Whispers: RecipientName
    }

    [Serializable]
    public class IgnoreCharacterRequest
    {
        public string targetCharacterName;
    }

    [Serializable]
    public class AccountIgnoreSourceDto
    {
        public string sourceCharacterId;
        public string sourceCharacterName;
        public string ignoredAccountId;
    }

    [Serializable]
    public class IgnoredCharactersResponse
    {
        public AccountIgnoreSourceDto[] sourceIgnores;
        public string[] ignoredCharacterIds;
    }

    // ===================== Wallet / Inventory DTOs =====================

    [Serializable]
    public class WalletBalanceDto
    {
        public int sortOrder;
        public long currencyItemId;
        public string currencyCode;
        public long amount;
        public string name;
        public string description;
        public string iconAddress;
    }

    [Serializable] private class WalletBalanceList { public WalletBalanceDto[] items; }

    [Serializable]
    public class WalletMutationRequest
    {
        public long currencyItemId;
        public long amount;
        public string reasonCode;
        public string refId;
    }

    [Serializable]
    public class InventoryItemDto
    {
        public long positionId;
        public long itemId;
        public long instanceId; // 0 if null
        public long quantity;

        public string name;
        public string description;
        public string iconAddress;
        public int rarityId;
        public int itemTypeId;
        public int itemSubtypeId; // 0 if null
        public int equipSlotId;   // 0 if null
        public bool stackable;
        public int maxStackSize;
        public bool consumable;
        public string bindType;
        public int levelReq;
        public int itemLevel;
    }

    [Serializable]
    public class InventoryPageDto
    {
        public string containerCode;
        public long limit;
        public long afterPositionId;     // 0 if null
        public long nextAfterPositionId; // 0 if null
        public InventoryItemDto[] items;
    }

    [Serializable]
    public class InventoryLootRequest
    {
        public long itemId;
        public long amount;
    }

    [Serializable]
    public class InventoryConsumeRequest
    {
        public string containerCode;
        public long positionId;
        public long amount;
    }



    // ===================== World Drops (Ground Loot) =====================

    // [Serializable]
    // public class SpawnWorldDropsRequestDto
    // {
    //     public string worldId;
    //     public string killerCharacterId;
    //     public string sourceEnemyId;
    //     public string sourceEnemyInstanceId;
    //     public float x;
    //     public float y;
    //     public float z;

    //     public int enemyLevel;
    //     public float scatterRadius;
    //     public int ownerReserveSeconds;
    //     public int dropTtlSeconds;
    // }

    // [Serializable]
    // public class WorldDropItemDto
    // {
    //     public long dropItemId;
    //     public long itemId;
    //     public long instanceId; // 0 if null
    //     public long quantity;
    //     public string name;
    //     public string description;
    //     public string iconAddress;
    //     public string prefabAddress;
    //     public int rarityId;
    // }

    [Serializable]
    public class WorldDropSummaryDto
    {
        public string dropId; // UUID string
        public string worldId;
        public float x;
        public float y;
        public float z;
        public string spawnedUtc;
        public string expiresUtc;
        public string ownerCharacterId;
        public string ownerExpiresUtc;
        public string sourceEnemyId;
        public string sourceEnemyInstanceId;
        public string state;
        public WorldDropItemDto[] items;
    }

    [Serializable]
    public class WorldDropListDto
    {
        public WorldDropDto[] drops;
    }

    [Serializable]
    public class LootWorldDropRequestDto
    {
        public string characterId;
    }


    // ===================== World Drops (Ground Loot) =====================

    [Serializable]
    public class SpawnWorldDropsRequestDto
    {
        public string enemyId;
        public string enemyInstanceId;
        public int enemyLevel;
        public string ownerCharacterId;
        public float x;
        public float y;
        public float z;
    }

    [Serializable]
    public class WorldDropItemDto
    {
        public long itemId;
        public long quantity;
        public string name;
        public string iconAddress;
        public string prefabAddress;
        public int rarityId;
    }

    [Serializable]
    public class WorldDropDto
    {
        public string dropId;
        public string worldId;
        public float x;
        public float y;
        public float z;
        public float rotX;
        public float rotY;
        public float rotZ;
        public float rotW;
        public string state;
        public string ownerCharacterId;
        public WorldDropItemDto[] items;
    }

    [Serializable]
    public class UpdateWorldDropTransformRequestDto
    {
        public string characterId;
        public string worldId;
        public float x;
        public float y;
        public float z;
        public float rotX;
        public float rotY;
        public float rotZ;
        public float rotW;
        public bool atRest;
    }

    [Serializable]
    public class SpawnWorldDropsResponseDto
    {
        public WorldDropDto[] drops;
    }

    // /// <summary>
    // /// Wrapper ONLY for Unity JsonUtility parsing. Backend GET returns a top-level array.
    // /// </summary>
    // [Serializable]
    // public class WorldDropListWrapperDto
    // {
    //     public WorldDropDto[] drops;
    // }





    // ===================== Internal HTTP implementations =====================

    private IEnumerator GetCharacter_Internal(string id, AuthKind kind, string overrideBearer, Action<CharacterDto> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{id}";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind, overrideBearer),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { ok?.Invoke(JsonUtility.FromJson<CharacterDto>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("JSON parse error: " + ex.Message); }
            },
            onFail: fail,
            allowRefresh: string.IsNullOrWhiteSpace(overrideBearer) // important
        );
    }


    private IEnumerator PostPose_Internal(string charId, PoseDto pose, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/pose";
        var json = JsonUtility.ToJson(pose);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }
    private IEnumerator GetCorpse_Internal(string charId, AuthKind kind, Action<CorpseDto> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/corpse";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 200 || req.responseCode == 204),
            onSuccess: req =>
            {
                if (req.responseCode == 204) { ok?.Invoke(null); return; }
                try { ok?.Invoke(JsonUtility.FromJson<CorpseDto>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("Parse corpse failed: " + ex.Message); }
            },
            onFail: fail
        );
    }

    private IEnumerator PostCorpse_Internal(string charId, CorpseDto dto, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/corpse";
        var json = JsonUtility.ToJson(dto);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }

    private IEnumerator DeleteCorpse_Internal(string charId, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/corpse";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildDelete(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }

    private IEnumerator GetCamera_Internal(string charId, AuthKind kind, Action<CameraStateDto> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/camera";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 200 || req.responseCode == 404),
            onSuccess: req =>
            {
                if (req.responseCode == 404) { ok?.Invoke(null); return; }
                try { ok?.Invoke(JsonUtility.FromJson<CameraStateDto>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("Parse camera failed: " + ex.Message); }
            },
            onFail: fail
        );
    }

    private IEnumerator PostCamera_Internal(string charId, CameraStateDto dto, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/camera";
        var json = JsonUtility.ToJson(dto);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 200 || req.responseCode == 204),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }

    private IEnumerator GetProgressView_Internal(string charId, AuthKind kind, Action<ProgressView> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/progress-view";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { ok?.Invoke(JsonUtility.FromJson<ProgressView>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("Parse progress-view failed: " + ex.Message); }
            },
            onFail: fail
        );
    }

    private IEnumerator PostProgress_Internal(string characterId, ProgressDto dto, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{characterId}/progress";
        var json = JsonUtility.ToJson(dto);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }

    private IEnumerator PostProgressAward_Internal(string characterId, AwardXpDto body, AuthKind kind, Action<ProgressView> onSuccess, Action<string> onError)
    {
        var url = $"{baseUrl}/characters/{characterId}/progress/award";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { onSuccess?.Invoke(JsonUtility.FromJson<ProgressView>(req.downloadHandler.text)); }
                catch (Exception ex) { onError?.Invoke("Parse award response failed: " + ex.Message); }
            },
            onFail: onError
        );
    }

    private IEnumerator PostProgressFlush_Internal(string characterId, ProgressFlushDto body, AuthKind kind, Action<ProgressView> onSuccess, Action<string> onError)
    {
        var url = $"{baseUrl}/characters/{characterId}/progress/flush";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { onSuccess?.Invoke(JsonUtility.FromJson<ProgressView>(req.downloadHandler.text)); }
                catch (Exception ex) { onError?.Invoke("Parse flush response failed: " + ex.Message); }
            },
            onFail: onError
        );
    }

    // ===================== Wallet / Inventory =====================

    private IEnumerator GetWallet_Internal(string characterId, AuthKind kind, Action<List<WalletBalanceDto>> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{characterId}/wallet";

        Debug.Log($"[AuthCheck] GetWallet kind={kind} " +
                $"playerBearerLen={(playerBearerToken?.Length ?? 0)} " +
                $"sessionBearerLen={(GameSession.AccessToken?.Length ?? 0)} " +
                $"playerRefreshLen={(playerRefreshToken?.Length ?? 0)} " +
                $"sessionRefreshLen={(GameSession.RefreshToken?.Length ?? 0)}");

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try
                {
                    // JsonUtility can't parse top-level arrays; wrap
                    string wrapped = "{\"items\":" + req.downloadHandler.text + "}";
                    var list = JsonUtility.FromJson<WalletBalanceList>(wrapped);
                    ok?.Invoke(list?.items != null ? new List<WalletBalanceDto>(list.items) : new List<WalletBalanceDto>());
                }
                catch (Exception ex)
                {
                    fail?.Invoke("Parse wallet failed: " + ex.Message);
                }
            },
            onFail: fail
        );
    }

    private IEnumerator GetInventoryPage_Internal(string characterId, string containerCode, long? afterPositionId, int limit, AuthKind kind,
        Action<InventoryPageDto> ok, Action<string> fail)
    {
        int safeLimit = Mathf.Clamp(limit, 1, 500);
        string container = string.IsNullOrWhiteSpace(containerCode) ? "BAG_MAIN" : containerCode.Trim();

        var url = $"{baseUrl}/characters/{characterId}/inventory?container={UnityWebRequest.EscapeURL(container)}&limit={safeLimit}";
        if (afterPositionId.HasValue && afterPositionId.Value > 0)
            url += $"&afterPositionId={afterPositionId.Value}";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { ok?.Invoke(JsonUtility.FromJson<InventoryPageDto>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("Parse inventory page failed: " + ex.Message); }
            },
            onFail: fail
        );
    }

    private IEnumerator WalletAdd_Internal(string characterId, WalletMutationRequest body, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{characterId}/wallet/add";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ =>
            {
                ok?.Invoke();
                InventoryEvents.RaiseInventoryChanged(characterId, "wallet_add");
            },
            onFail: fail
        );
    }

    private IEnumerator WalletSpend_Internal(string characterId, WalletMutationRequest body, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{characterId}/wallet/spend";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ =>
            {
                ok?.Invoke();
                InventoryEvents.RaiseInventoryChanged(characterId, "wallet_spend");
            },
            onFail: fail
        );
    }

    private IEnumerator InventoryLoot_Internal(string characterId, InventoryLootRequest body, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{characterId}/inventory/loot";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ =>
            {
                ok?.Invoke();
                InventoryEvents.RaiseInventoryChanged(characterId, "inventory_loot");
            },
            onFail: fail
        );
    }

    private IEnumerator InventoryConsume_Internal(string characterId, InventoryConsumeRequest body, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{characterId}/inventory/consume";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ =>
            {
                ok?.Invoke();
                InventoryEvents.RaiseInventoryChanged(characterId, "inventory_consumed");
            },
            onFail: fail
        );
    }

    private IEnumerator GetMyIgnores_Internal(AuthKind kind, Action<IgnoredCharactersResponse> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/me/ignores";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { ok?.Invoke(JsonUtility.FromJson<IgnoredCharactersResponse>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("Parse ignores failed: " + ex.Message); }
            },
            onFail: fail
        );
    }

    private IEnumerator PostIgnoreCharacter_Internal(IgnoreCharacterRequest request, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/me/ignores";
        var json = JsonUtility.ToJson(request);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }

    private IEnumerator DeleteIgnoreCharacter_Internal(IgnoreCharacterRequest request, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/me/ignores";
        var json = JsonUtility.ToJson(request);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildDeleteJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }

    private IEnumerator Login_Internal(string username, string password, Action onSuccess, Action<string> onError)
    {



        var url = $"{baseUrl}/auth/login";
        var body = new LoginRequest { username = username, password = password };
        var json = JsonUtility.ToJson(body);

        using var req = new UnityWebRequest(url, "POST");
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        req.timeout = Mathf.CeilToInt(timeoutSeconds);

        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success && req.responseCode == 200)
        {
            try
            {
                var resp = JsonUtility.FromJson<LoginResponse>(req.downloadHandler.text);

                Debug.Log($"[ServerApi] Login SUCCESS instanceId={GetInstanceID()} scene={gameObject.scene.name} " +
                    $"accessLen={(resp.accessToken?.Length ?? 0)} refreshLen={(resp.refreshToken?.Length ?? 0)} " +
                    $"accountId={resp.accountId} username={resp.username}");

                playerBearerToken = resp.accessToken;
                playerRefreshToken = resp.refreshToken;
                SavePlayerAuthToPrefs(resp.accessToken, resp.refreshToken, resp.accountId, resp.username);

                GameSession.AccessToken = resp.accessToken;
                GameSession.RefreshToken = resp.refreshToken;
                GameSession.AccountId = resp.accountId;
                GameSession.Username = resp.username;



                StartAutoRefresh();


                Debug.Log($"[ServerApi] Login STORED instanceId={GetInstanceID()} " +
                        $"playerBearerLen={(playerBearerToken?.Length ?? 0)} playerRefreshLen={(playerRefreshToken?.Length ?? 0)} " +
                        $"sessionBearerLen={(GameSession.AccessToken?.Length ?? 0)} sessionRefreshLen={(GameSession.RefreshToken?.Length ?? 0)}");

                onSuccess?.Invoke();
            }
            catch (Exception ex)
            {
                onError?.Invoke("Parse login failed: " + ex.Message);
            }
        }
        else
        {
            onError?.Invoke($"Login failed: {req.responseCode} {req.error}");
        }
    }

    private IEnumerator GetMyCharacters_Internal(AuthKind kind, Action<List<CharacterSummary>> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/me/characters";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try
                {
                    string wrapped = "{\"items\":" + req.downloadHandler.text + "}";
                    var list = JsonUtility.FromJson<CharacterSummaryList>(wrapped);
                    ok?.Invoke(list?.items != null ? new List<CharacterSummary>(list.items) : new List<CharacterSummary>());
                }
                catch (Exception ex)
                {
                    fail?.Invoke("Parse error: " + ex.Message);
                }
            },
            onFail: fail
        );
    }
    [Serializable] public class RegisterRequest { public string username; public string email; public string password; }

    private IEnumerator Register_Internal(string username, string email, string password, Action onOk, Action<string> onErr)
    {
        var url = $"{baseUrl}/auth/register";
        var body = new RegisterRequest { username = username, email = email, password = password };
        var json = JsonUtility.ToJson(body);

        using var req = new UnityWebRequest(url, "POST");
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        req.timeout = Mathf.CeilToInt(timeoutSeconds);

        yield return req.SendWebRequest();

        if (req.result == UnityWebRequest.Result.Success && (req.responseCode == 201 || req.responseCode == 200))
            onOk?.Invoke();
        else
            onErr?.Invoke($"Register failed: {req.responseCode} {req.error}");
    }

    [Serializable] public class CreateCharacterRequest { public string name; }

    private IEnumerator CreateCharacter_Internal(string name, AuthKind kind, Action<CharacterSummary> ok, Action<string> err)
    {
        var url = $"{baseUrl}/characters";
        var body = new CreateCharacterRequest { name = name };
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req =>
                req.result == UnityWebRequest.Result.Success &&
                (req.responseCode == 201 || req.responseCode == 200 || req.responseCode == 409),
            onSuccess: req =>
            {
                if (req.responseCode == 409) { err?.Invoke("Name already taken."); return; }

                try { ok?.Invoke(JsonUtility.FromJson<CharacterSummary>(req.downloadHandler.text)); }
                catch (Exception ex) { err?.Invoke("Parse create-character failed: " + ex.Message); }
            },
            onFail: err
        );
    }

    private IEnumerator GetEffectiveStats_Internal(string charId, AuthKind kind, Action<EffectiveStatsView> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/effective-stats";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { ok?.Invoke(JsonUtility.FromJson<EffectiveStatsView>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("Parse effective-stats failed: " + ex.Message); }
            },
            onFail: fail
        );
    }

    private IEnumerator GetSnapshot_Internal(string charId, AuthKind kind, Action<CharacterSnapshotDto> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/characters/{charId}/snapshot";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try { ok?.Invoke(JsonUtility.FromJson<CharacterSnapshotDto>(req.downloadHandler.text)); }
                catch (Exception ex) { fail?.Invoke("Parse snapshot failed: " + ex.Message); }
            },
            onFail: fail
        );
    }

    // ===================== World Drops (Ground Loot) =====================

    private IEnumerator SpawnWorldDrops_Internal(
        string worldId, SpawnWorldDropsRequestDto dto, AuthKind kind,
        Action<SpawnWorldDropsResponseDto> ok, Action<string> fail)
    {
        var url = $"{baseUrl}/world/{worldId}/drops/spawn";
        var json = JsonUtility.ToJson(dto);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try
                {
                    var body = req.downloadHandler.text ?? string.Empty;
                    var trimmed = body.TrimStart();

                    SpawnWorldDropsResponseDto parsed;
                    if (!string.IsNullOrEmpty(trimmed) && trimmed.StartsWith("["))
                    {
                        // Support backend responses that return root array instead of an object wrapper.
                        var wrapped = "{\"drops\":" + body + "}";
                        parsed = JsonUtility.FromJson<SpawnWorldDropsResponseDto>(wrapped);
                    }
                    else
                    {
                        parsed = JsonUtility.FromJson<SpawnWorldDropsResponseDto>(body);
                    }

                    if (parsed == null) parsed = new SpawnWorldDropsResponseDto { drops = Array.Empty<WorldDropDto>() };
                    if (parsed.drops == null) parsed.drops = Array.Empty<WorldDropDto>();
                    ok?.Invoke(parsed);
                }
                catch (Exception ex)
                {
                    fail?.Invoke("Parse world-drop spawn failed: " + ex.Message);
                }
            },
            onFail: fail
        );
    }


    private IEnumerator GetWorldDrops_Internal(
        string worldId, string characterId, float x, float y, float z, float radius,
        AuthKind kind, Action<WorldDropListDto> ok, Action<string> fail)
    {
        var url =
            $"{baseUrl}/world/{worldId}/drops" +
            $"?characterId={UnityWebRequest.EscapeURL(characterId)}&x={x}&y={y}&z={z}&radius={radius}";

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildGet(url, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 200,
            onSuccess: req =>
            {
                try
                {
                    var body = req.downloadHandler.text ?? "";

                    // Backend returns List<WorldDropDto> => JSON ARRAY at root.
                    // JsonUtility cannot parse root arrays, so wrap it deterministically.
                    // Example: [ {...}, {...} ] => { "drops": [ {...}, {...} ] }
                    var wrapped = "{\"drops\":" + body + "}";

                    var parsed = JsonUtility.FromJson<WorldDropListDto>(wrapped);
                    if (parsed == null) parsed = new WorldDropListDto { drops = Array.Empty<WorldDropDto>() };
                    if (parsed.drops == null) parsed.drops = Array.Empty<WorldDropDto>();

                    ok?.Invoke(parsed);
                }
                catch (Exception ex)
                {
                    fail?.Invoke("Parse world-drop list failed: " + ex.Message);
                }
            },
            onFail: fail
        );
    }


    private IEnumerator LootWorldDrop_Internal(
        string dropId, LootWorldDropRequestDto body, AuthKind kind,
        Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/world/drops/{dropId}/loot";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && req.responseCode == 204,
            onSuccess: _ =>
            {
                ok?.Invoke();

                // characterId is in body
                if (!string.IsNullOrWhiteSpace(body?.characterId))
                    InventoryEvents.RaiseInventoryChanged(body.characterId, "world_drop_looted");
            },
            onFail: fail
        );
    }


    private IEnumerator UpdateWorldDropTransform_Internal(
        string dropId, UpdateWorldDropTransformRequestDto body, AuthKind kind,
        Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/world/drops/{dropId}/transform";
        var json = JsonUtility.ToJson(body);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }


    private IEnumerator PostChatAudit_Internal(ChatAuditDto dto, AuthKind kind, Action ok, Action<string> fail)
    {
        var url = $"{baseUrl}/chat/audit";
        var json = JsonUtility.ToJson(dto);

        yield return SendWithAutoRefresh(
            kind: kind,
            buildRequest: () => BuildPostJson(url, json, kind),
            isSuccess: req => req.result == UnityWebRequest.Result.Success && (req.responseCode == 204 || req.responseCode == 200),
            onSuccess: _ => ok?.Invoke(),
            onFail: fail
        );
    }

    public static Riviana.Domain.CombatSnapshot ToDomain(CharacterSnapshotDto dto)
    {
        if (dto == null)
            return default; // structs can't be null

        return new Riviana.Domain.CombatSnapshot
        {
            level = dto.level,
            baseStats = new Riviana.Domain.BaseStats
            {
                str = dto.baseStats.str,
                agi = dto.baseStats.agi,
                @int = dto.baseStats.intel,
                vitality = dto.baseStats.vitality
            },
            derived = new Riviana.Domain.DerivedTuning
            {
                baseHpPerVit = dto.derived.baseHpPerVit,
                baseResource = dto.derived.baseResource,
                baseCritChance = dto.derived.baseCritChance,
                baseAttackSpeed = dto.derived.baseAttackSpeed
            },
            offence = new Riviana.Domain.Offence
            {
                rangedPower = dto.offence.rangedPower,
                spellPower = dto.offence.spellPower,
                critChance = dto.offence.critChance,
                critDamageMultiplier = dto.offence.critDamageMultiplier
            },
            defence = new Riviana.Domain.Defence
            {
                armor = dto.defence.armor,
                resilience = dto.defence.resilience
            }
        };
    }



    // refresh token ---------

    [Serializable]
    public class RefreshRequest { public string refreshToken; }

    [Serializable]
    public class RefreshResponse
    {
        public string accessToken;
        public string refreshToken;
        public long accessExpiresInSeconds;
    }

    private bool _refreshInFlight;

    private IEnumerator RefreshAccessToken(Action onOk, Action<string> onErr)
    {
        if (_refreshInFlight)
        {
            // Optional: wait until current refresh completes, then return based on whether token is now present.
            while (_refreshInFlight) yield return null;
            if (!string.IsNullOrWhiteSpace(playerBearerToken)) onOk?.Invoke();
            else onErr?.Invoke("Refresh failed (in-flight ended with no token).");
            yield break;
        }

        if (string.IsNullOrWhiteSpace(playerRefreshToken))
        {
            onErr?.Invoke("No refresh token available.");
            yield break;
        }

        _refreshInFlight = true;

        var url = $"{baseUrl}/auth/refresh";
        var json = JsonUtility.ToJson(new RefreshRequest { refreshToken = playerRefreshToken });

        using var req = new UnityWebRequest(url, "POST");
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        req.timeout = Mathf.CeilToInt(timeoutSeconds);

        yield return req.SendWebRequest();

        _refreshInFlight = false;

        if (req.result == UnityWebRequest.Result.Success && req.responseCode == 200)
        {
            try
            {
                var resp = JsonUtility.FromJson<RefreshResponse>(req.downloadHandler.text);
                playerBearerToken = resp.accessToken;
                playerRefreshToken = resp.refreshToken;

                SavePlayerAuthToPrefs(resp.accessToken, resp.refreshToken, GameSession.AccountId, GameSession.Username);

                GameSession.AccessToken = resp.accessToken;
                GameSession.RefreshToken = resp.refreshToken;

                onOk?.Invoke();
            }
            catch (Exception ex)
            {
                onErr?.Invoke("Parse refresh failed: " + ex.Message);
            }
        }
        else
        {
            // If refresh fails -> treat as logged out and force relogin
            bool hardAuthFailure = req.responseCode == 401 || req.responseCode == 400;

            if (hardAuthFailure)
            {
                ClearPlayerAuthPrefs();
            }

            onErr?.Invoke($"Refresh failed: {req.responseCode} {req.error}");
        }
    }

    private void ClearPlayerAuthPrefs()
    {
        Debug.LogWarning("[Auth] Server.Api.ClearPlayerAuthPrefs CALLED\n" + Environment.StackTrace);
        StopAutoRefresh();
        PlayerPrefs.DeleteKey(PrefKey("token"));
        PlayerPrefs.DeleteKey(PrefKey("refreshToken"));
        PlayerPrefs.DeleteKey(PrefKey("accountId"));
        PlayerPrefs.DeleteKey(PrefKey("username"));
        PlayerPrefs.Save();

        playerBearerToken = "";
        playerRefreshToken = "";

        GameSession.AccessToken = "";
        GameSession.RefreshToken = "";
        GameSession.AccountId = "";
        GameSession.Username = "";
    }

    public void ClearPlayerAuth()
    {
        ClearPlayerAuthPrefs();
        GameSession.Clear();
    }

    // Refresh token stuff ... ----
    // Refresh token stuff ... ----
    // Refresh token stuff ... ----

    private Coroutine _autoRefreshCo;
    [SerializeField] private float proactiveRefreshLeewaySeconds = 120f; // refresh 2 mins before exp
    [SerializeField] private float minAutoRefreshIntervalSeconds = 60f;  // don't spam


    private void StartAutoRefresh()
    {
        if (_autoRefreshCo != null) StopCoroutine(_autoRefreshCo);
        _autoRefreshCo = StartCoroutine(AutoRefreshLoop());
    }

    private void StopAutoRefresh()
    {
        if (_autoRefreshCo != null)
        {
            StopCoroutine(_autoRefreshCo);
            _autoRefreshCo = null;
        }
    }

    private IEnumerator AutoRefreshLoop()
    {
        // Only for player auth, never dedicated server.
        while (!IsDedicatedServer)
        {
            // If we’re not logged in, stop looping.
            if (string.IsNullOrWhiteSpace(playerBearerToken) || string.IsNullOrWhiteSpace(playerRefreshToken))
            {
                _autoRefreshCo = null;
                yield break;
            }

            // Compute how long until we should refresh.
            float waitSeconds = ComputeSecondsUntilProactiveRefresh(playerBearerToken, proactiveRefreshLeewaySeconds);

            // If parsing failed, fall back to a conservative interval (e.g. 10 minutes).
            if (waitSeconds <= 0f) waitSeconds = 600f;

            // Clamp to avoid extremely small/large waits.
            waitSeconds = Mathf.Clamp(waitSeconds, minAutoRefreshIntervalSeconds, 3600f);

            yield return new WaitForSecondsRealtime(waitSeconds);

            // Attempt refresh
            bool ok = false;
            string err = null;

            yield return RefreshAccessToken(
                onOk: () => ok = true,
                onErr: e => err = e);

            if (!ok)
            {
                // If refresh fails, treat as logout.
                ClearPlayerAuthPrefs();
                // Optional: surface a UI event here.
                yield break;
            }
        }
    }

    private static float ComputeSecondsUntilProactiveRefresh(string jwt, float leewaySeconds)
    {
        // JWT: header.payload.signature (base64url)
        var parts = jwt.Split('.');
        if (parts.Length < 2) return -1f;

        try
        {
            string payloadJson = Base64UrlDecodeToString(parts[1]);

            // Minimal exp extraction without a full JSON parser:
            // Use JsonUtility by wrapping in a DTO with just "exp".
            // BUT JsonUtility needs a known field name and payload is not a Unity-serializable root type.
            // We'll do a small string search for "exp":<number>.
            long expUnix = ExtractExpUnix(payloadJson);
            if (expUnix <= 0) return -1f;

            long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long refreshAt = expUnix - (long)leewaySeconds;
            long delta = refreshAt - nowUnix;

            return delta;
        }
        catch
        {
            return -1f;
        }
    }

    private static string Base64UrlDecodeToString(string base64Url)
    {
        string s = base64Url.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }
        var bytes = Convert.FromBase64String(s);
        return Encoding.UTF8.GetString(bytes);
    }

    private static long ExtractExpUnix(string json)
    {
        // very small/fast parse: look for "exp":
        int idx = json.IndexOf("\"exp\"", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return -1;

        idx = json.IndexOf(':', idx);
        if (idx < 0) return -1;
        idx++;

        // skip whitespace
        while (idx < json.Length && char.IsWhiteSpace(json[idx])) idx++;

        // read digits
        int start = idx;
        while (idx < json.Length && char.IsDigit(json[idx])) idx++;

        if (start == idx) return -1;

        if (long.TryParse(json.Substring(start, idx - start), out var exp))
            return exp;

        return -1;
    }

    // manual refresh token on api calls
    private IEnumerator SendWithAutoRefresh(
    AuthKind kind,
    Func<UnityWebRequest> buildRequest,
    Func<UnityWebRequest, bool> isSuccess,
    Action<UnityWebRequest> onSuccess,
    Action<string> onFail,
    bool allowRefresh = true)
    {

        if (string.IsNullOrEmpty(playerRefreshToken) && !string.IsNullOrEmpty(GameSession.RefreshToken))
        {
            playerRefreshToken = GameSession.RefreshToken;
        }

        //#if UNITY_EDITOR || DEVELOPMENT_BUILD
        // Debug.Log($"[HTTP] instanceId={GetInstanceID()} kind={kind} allowRefresh={allowRefresh} dedicated={IsDedicatedServer} " +
        //           $"playerBearerLen={(playerBearerToken?.Length ?? 0)} playerRefreshLen={(playerRefreshToken?.Length ?? 0)} " +
        //           $"sessionBearerLen={(GameSession.AccessToken?.Length ?? 0)} sessionRefreshLen={(GameSession.RefreshToken?.Length ?? 0)} " +
        //           $"url={buildRequest().url}");
        //#endif

        //#if UNITY_EDITOR || DEVELOPMENT_BUILD
        //Debug.Log($"[HTTP] kind={kind} dedicated={IsDedicatedServer} hasRefresh={!string.IsNullOrWhiteSpace(playerRefreshToken)} url={buildRequest().url}");
        //#endif
        // Local function to run one attempt
        IEnumerator AttemptOnce(Action<UnityWebRequest> onDone)
        {
            var req = buildRequest();

            yield return req.SendWebRequest();
            onDone(req);
        }

        UnityWebRequest lastReq = null;

        // Attempt #1
        yield return AttemptOnce(req => lastReq = req);

        if (lastReq != null && isSuccess(lastReq))
        {
            try { onSuccess?.Invoke(lastReq); }
            finally { lastReq.Dispose(); }
            yield break;
        }

        if (allowRefresh && kind == AuthKind.Player && lastReq != null && lastReq.responseCode == 401 && string.IsNullOrWhiteSpace(playerRefreshToken))
        {
            if (IsDedicatedServer)
            {
                onFail?.Invoke($"{lastReq.method} {lastReq.url} unauthorized: dedicated server attempted PLAYER auth; use ServerApi.I.Server.* (service auth) or ensure endpoint allows service token.");
            }
            else
            {
                onFail?.Invoke($"{lastReq.method} {lastReq.url} unauthorized and no refresh token is available (re-login required).");
            }
            lastReq.Dispose();
            yield break;
        }


        // Only refresh on 401, only for player-auth calls, and only if we have a refresh token.
        bool shouldTryRefresh =
            allowRefresh &&
            !IsDedicatedServer &&
            (kind == AuthKind.Player) &&
            (lastReq != null) &&
            (lastReq.responseCode == 401) &&
            !string.IsNullOrWhiteSpace(playerRefreshToken);

        if (shouldTryRefresh)
        {
            Debug.LogWarning($"[Auth] 401 BEFORE REFRESH url={lastReq.url}\nbody={lastReq.downloadHandler?.text}");
        }


        if (!shouldTryRefresh)
        {
            string err = lastReq == null
                ? "Request failed: null request."
                : $"{lastReq.method} {lastReq.url} failed: {lastReq.responseCode} {lastReq.error}";

            lastReq?.Dispose();
            onFail?.Invoke(err);
            yield break;
        }


        // Dispose the first failed request before refreshing
        lastReq.Dispose();

        // Refresh
        bool refreshed = false;
        string refreshErr = null;

        yield return RefreshAccessToken(
            onOk: () => refreshed = true,
            onErr: e => refreshErr = e);

        if (!refreshed)
        {
            // RefreshAccessToken already calls ClearPlayerAuthPrefs() on failure in your code
            onFail?.Invoke("Unauthorized and refresh failed: " + (refreshErr ?? "unknown"));
            yield break;
        }

        // Attempt #2 (retry once)
        yield return AttemptOnce(req => lastReq = req);

        if (lastReq != null && isSuccess(lastReq))
        {
            try { onSuccess?.Invoke(lastReq); }
            finally { lastReq.Dispose(); }
            yield break;
        }

        // If still unauthorized after refresh, treat as logout (refresh token expired/revoked)
        if (lastReq != null && lastReq.responseCode == 401)
        {
            Debug.LogWarning($"[Auth] 401 AFTER REFRESH url={lastReq.url}\nbody={lastReq.downloadHandler?.text}");
            ClearPlayerAuthPrefs();
            //Debug.LogWarning("NOT CLEARING TEMPORARILY");
            string err = $"{lastReq.method} {lastReq.url} unauthorized after refresh (logged out).";
            lastReq.Dispose();
            onFail?.Invoke(err);
            yield break;
        }

        // Final failure
        {
            string err = lastReq == null
                ? "Request failed: null request (after refresh)."
                : $"{lastReq.method} {lastReq.url} failed after refresh: {lastReq.responseCode} {lastReq.error}";

            lastReq?.Dispose();
            onFail?.Invoke(err);
        }
    }





}
