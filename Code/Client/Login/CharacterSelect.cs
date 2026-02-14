using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.Assertions;
using TMPro;
using System.Collections;
using System.Collections.Generic;

public sealed class CharacterSelectPanel : MonoBehaviour
{
    [Header("UI (assign in inspector)")]
    [SerializeField] private RectTransform listRoot;      // ScrollView/Viewport/Content
    [SerializeField] private CharacterRowView rowPrefab;  // a prefab with CharacterRowView
    [SerializeField] private TMP_Text statusText;         // optional “Loading…” label



    // New character creation:
    [SerializeField] private TMP_InputField newCharName;
    [SerializeField] private Button createCharButton;

    void Awake()
    {
        if (createCharButton) createCharButton.onClick.AddListener(() => StartCoroutine(CreateCharacter()));
    }

    IEnumerator CreateCharacter()
    {
        string name = (newCharName ? newCharName.text : "").Trim();
        if (name.Length < 3) { SetStatus("Name too short."); yield break; }

        SetStatus("Creating…");
        ServerApi.CharacterSummary created = null; string err = null; bool done = false;

        yield return ServerApi.I.CreateCharacter(name,
            ok: s => { created = s; done = true; },
            err: e => { err = e; done = true; });

        if (!done || created == null) { SetStatus(err ?? "Create failed."); yield break; }

        // Add to list without reloading everything:
        var row = Instantiate(rowPrefab, listRoot);
        row.transform.localScale = Vector3.one;
        row.Bind(new ServerApi.CharacterSummary
        {
            characterId = created.characterId,
            name = created.name,
            level = created.level,
            xp = created.xp
        }, OnPickCharacter);

        newCharName.text = "";
        SetStatus("");
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(listRoot);
    }

    private void OnEnable() => StartCoroutine(LoadList());

    private IEnumerator LoadList()
    {
        if (!ServerApi.I)
        {
            SetStatus("Server API missing.");
            yield break;
        }

        SetStatus("Loading…");
        Clear();

        List<ServerApi.CharacterSummary> list = null;
        string err = null; bool done = false;

        yield return ServerApi.I.GetMyCharacters(
            ok: l => { list = l; done = true; },
            fail: e => { err = e; done = true; }
        );

        if (!done || list == null)
        {
            SetStatus(err ?? "Failed.");
            yield break;
        }

        SetStatus(list.Count == 0 ? "No characters yet." : "");

        foreach (var dto in list)
        {
            var row = Instantiate(rowPrefab, listRoot); // parents with worldPositionStays=false
            row.transform.localScale = Vector3.one;
            row.Bind(dto, OnPickCharacter);
        }

        // One rebuild after all rows exist (makes them appear in the Viewport immediately)
        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(listRoot);
    }

    private void OnPickCharacter(string characterId)
    {
        GameSession.SelectedCharacterId = characterId;
        SetStatus("Entering world...");
        gameObject.SetActive(false); // optional: prevent double clicks
    }


    private void Clear()
    {
        for (int i = listRoot.childCount - 1; i >= 0; i--)
            Destroy(listRoot.GetChild(i).gameObject);
    }

    private void SetStatus(string s)
    {
        if (statusText) statusText.text = s ?? "";
    }
}
