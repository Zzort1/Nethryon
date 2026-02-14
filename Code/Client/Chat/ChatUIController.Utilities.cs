using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Riviana.Client;
using Riviana.Client.Targeting;
using Riviana.Client.Party;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Riviana.Client.Chat
{
    public sealed partial class ChatUIController : MonoBehaviour
    {
        private string FormatMessageWithLinks(string message)
        {
            if (string.IsNullOrEmpty(message)) return string.Empty;

            var matches = LinkRegex.Matches(message);
            if (matches.Count == 0)
                return EscapeText(message);

            var sb = new StringBuilder();
            int lastIndex = 0;

            foreach (Match match in matches)
            {
                if (match.Index > lastIndex)
                    sb.Append(EscapeText(message.Substring(lastIndex, match.Index - lastIndex)));

                string url = match.Value;
                string safeUrl = EscapeText(url);
                string linkId = $"url:{url}";
                sb.Append($"<link={linkId}><color={ColorToHex(linkColor)}><u>{safeUrl}</u></color></link>");

                lastIndex = match.Index + match.Length;
            }

            if (lastIndex < message.Length)
                sb.Append(EscapeText(message.Substring(lastIndex)));

            return sb.ToString();
        }

        private void UpdatePlaceholderVisibility(bool focused)
        {
            if (_inputPlaceholder == null || inputField == null) return;

            bool showPlaceholder = !focused && string.IsNullOrEmpty(inputField.text);
            var color = _inputPlaceholderColor;
            color.a = showPlaceholder ? _inputPlaceholderColor.a : 0f;
            _inputPlaceholder.color = color;
        }

        private void OpenUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;

            string trimmed = url.Trim();
            if (!trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = $"https://{trimmed}";
            }

            Application.OpenURL(trimmed);
        }

        private static string EscapeText(string value)
        {
            if (string.IsNullOrEmpty(value)) return string.Empty;
            return value
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;");
        }

        private static string ColorToHex(Color color)
        {
            return $"#{ColorUtility.ToHtmlStringRGB(color)}";
        }

        private static string LevelToHex(int level)
        {
            level = Mathf.Clamp(level, 1, 100);

            if (level == 100) return "#800080";        // purple
            if (level >= 90) return "#87CEFA";        // light blue (90-99)
            if (level >= 80) return "#00008B";        // dark blue  (80-89)
            if (level >= 70) return "#FF7F7F";        // light red  (70-79)
            if (level >= 60) return "#8B0000";        // dark red   (60-69)
            if (level >= 50) return "#FFFF99";        // light yellow (50-59)
            if (level >= 40) return "#B8860B";        // dark yellow  (40-49)
            if (level >= 30) return "#90EE90";        // light green  (30-39)
            if (level >= 20) return "#006400";        // dark green   (20-29)
            if (level >= 10) return "#C0C0C0";        // light grey   (10-19)
            return "#808080";                          // grey        (1-9)
        }
    }
}
