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
        private struct SenderMeta
        {
            public SenderMeta(string senderName, string characterId, int senderLevel)
            {
                SenderName = senderName;
                CharacterId = characterId;
                SenderLevel = senderLevel <= 0 ? 1 : senderLevel;
            }

            public string SenderName;
            public string CharacterId;
            public int SenderLevel;
        }

        private struct ResolvedSender
        {
            public ulong SenderNetId;
            public string CharacterId;
            public string SenderName;
            public int SenderLevel;
        }

        private struct IgnoredEntry
        {
            public string DisplayName;
            public string CharacterId;
            public ulong NetId;
        }
    }
}
