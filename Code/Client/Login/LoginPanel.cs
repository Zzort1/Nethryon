using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using TMPro;
using Riviana.Client.Chat;

public class LoginPanel : MonoBehaviour
{
    //   public TMP_InputField username;
    //   public TMP_InputField password;
    //   public Button loginButton;
    // public TextMeshProUGUI status;


    [Header("Login UI")]
    [SerializeField] TMP_InputField username;
    [SerializeField] TMP_InputField password;
    [SerializeField] TMP_Text status;
    [SerializeField] Button loginButton;

    [Header("Register UI")]
    [SerializeField] TMP_InputField regUsername;
    [SerializeField] TMP_InputField regEmail;
    [SerializeField] TMP_InputField regPassword;
    [SerializeField] Button registerAccountButton;

    // show hide the register account
    [SerializeField] private GameObject registerBlock;
    [SerializeField] private GameObject loginBlock;            // optional: hide login while showing register
    [SerializeField] private Button showRegisterPanelButton;
    [SerializeField] private Button cancelRegisterButton;      // optional

    void Start()
    {
        loginButton.onClick.AddListener(() => StartCoroutine(DoLogin()));
        registerAccountButton.onClick.AddListener(() => StartCoroutine(DoRegister()));
    }

    void Awake()
    {
        if (registerBlock) registerBlock.SetActive(false);

        if (showRegisterPanelButton)
        {
            showRegisterPanelButton.interactable = true;
            showRegisterPanelButton.onClick.RemoveAllListeners();
            showRegisterPanelButton.onClick.AddListener(() =>
            {
                Debug.Log("[LoginPanel] ShowRegisterButton clicked");
                ToggleRegister(true);
            });
        }

        if (cancelRegisterButton)
        {
            cancelRegisterButton.onClick.RemoveAllListeners();
            cancelRegisterButton.onClick.AddListener(() =>
            {
                Debug.Log("[LoginPanel] CancelRegister clicked");
                ToggleRegister(false);
            });
        }
    }

    IEnumerator DoLogin()
    {
        // status.text = "Logging in...";
        // yield return ServerApi.I.Login(username.text, password.text,
        //   onSuccess: () => { status.text = "OK"; UnityEngine.SceneManagement.SceneManager.LoadScene("CharacterSelect"); },
        //   onError:   e => { status.text = e; });
        if (!ServerApi.I) yield break;
        status.text = "Logging in…";
        string err = null; bool ok = false;

        yield return ServerApi.I.Login(
            username.text.Trim(), password.text,
            onSuccess: () => ok = true,
            onError: e => err = e
        );

        if (!ok) { status.text = err ?? "Login failed."; yield break; }

        yield return LoadAccountIgnores();

        // go to CharacterSelect scene
        UnityEngine.SceneManagement.SceneManager.LoadScene("CharacterSelect");
    }


    IEnumerator DoRegister()
    {
        if (!ServerApi.I) yield break;
        string u = regUsername.text.Trim();
        string p = regPassword.text;
        string em = regEmail.text.Trim();

        if (u.Length < 3) { status.text = "Username too short."; yield break; }
        if (p.Length < 6) { status.text = "Password too short."; yield break; }

        status.text = "Creating account…";
        string err = null; bool ok = false;

        yield return ServerApi.I.Register(u, em, p,
            onOk: () => ok = true,
            onErr: e => err = e);

        if (!ok) { status.text = err ?? "Register failed."; yield break; }

        status.text = "Account created. Logging in…";

        // Auto-login after signup
        yield return DoLoginAfterRegister(u, p);
    }

    IEnumerator DoLoginAfterRegister(string u, string p)
    {
        string err = null; bool ok = false;
        yield return ServerApi.I.Login(u, p,
            onSuccess: () => ok = true,
            onError: e => err = e);
        if (!ok) { status.text = err ?? "Login failed."; yield break; }
        yield return LoadAccountIgnores();
        UnityEngine.SceneManagement.SceneManager.LoadScene("CharacterSelect");
    }

    IEnumerator LoadAccountIgnores()
    {
        if (!ServerApi.I) yield break;

        ServerApi.IgnoredCharactersResponse response = null;
        string err = null; bool done = false;

        yield return ServerApi.I.GetMyIgnores(
            ok: r => { response = r; done = true; },
            fail: e => { err = e; done = true; }
        );

        if (!done || response == null)
        {
            Debug.LogWarning($"[LoginPanel] Ignore list load failed: {err ?? "Unknown error"}");
            yield break;
        }

        ChatIgnoreService.ApplyServerIgnoreResponse(response);
    }

    // Optional: toggle register panel with a “Create Account” link
    public void ToggleRegister(bool show)
    {
        Debug.Log("[LoginPanel] ToggleRegister(" + show + ")");
        if (registerBlock) registerBlock.SetActive(show);
        if (loginBlock) loginBlock.SetActive(!show);
        status.SetText("");
        regUsername.SetTextWithoutNotify("");
        regEmail.SetTextWithoutNotify("");
        regPassword.SetTextWithoutNotify("");
    }
}
