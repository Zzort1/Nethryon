using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;


public sealed class CharacterRowView : MonoBehaviour
{
    [Header("Refs (TMP)")]
    [SerializeField] private TextMeshProUGUI nameText;
    [SerializeField] private TextMeshProUGUI levelText;
    // [SerializeField] private TextMeshProUGUI xpText;      // optional
    [SerializeField] private Button selectButton;

    private string _characterId;
    private Action<string> _onSelected;

    public void Bind(ServerApi.CharacterSummary dto, Action<string> onSelected)
    {
        _characterId = dto.characterId;
        _onSelected = onSelected;

        if (nameText) nameText.text = dto.name;
        if (levelText) levelText.text = $"Lv {dto.level}";
        // if (xpText)    xpText.text    = $"{dto.xp} XP";

        if (selectButton)
        {
            selectButton.onClick.RemoveAllListeners();
            selectButton.onClick.AddListener(() => _onSelected?.Invoke(_characterId));
        }
    }
}

