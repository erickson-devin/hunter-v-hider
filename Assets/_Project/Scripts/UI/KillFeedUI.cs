using System.Collections.Generic;
using TMPro;
using UnityEngine;
using HunterVsHider.Managers;
using HunterVsHider.Player;

namespace HunterVsHider.UI
{
    /// <summary>
    /// Top-left list of recent eliminations, shown during CombatPhase and MatchEnd. It only draws what
    /// MatchManager.OnElimination reports, so the killer's name appears only for the killer's own team.
    /// Builds its own Screen Space - Overlay canvas at runtime, so no scene setup is needed.
    /// </summary>
    public class KillFeedUI : MonoBehaviour
    {
        private static KillFeedUI _instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null || Object.FindAnyObjectByType<KillFeedUI>() != null) return;
            new GameObject("_KillFeedUI").AddComponent<KillFeedUI>();
        }

        private const int MaxLines = 5;
        private const float LineLifetime = 6f;
        private const float FadeDuration = 1f;
        private const float RowHeight = 36f;
        private const float RowSpacing = 4f;
        private const float RowPadding = 14f;
        private const float MaxRowWidth = 640f;

        private struct Line
        {
            public string text;
            public float time;
        }

        private sealed class Row
        {
            public RectTransform rect;
            public CanvasGroup group;
            public TextMeshProUGUI text;
        }

        private GameObject root;
        private readonly List<Row> rows = new List<Row>();
        // Newest first.
        private readonly List<Line> lines = new List<Line>();
        private bool dirty;
        private bool subscribed;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            BuildUI();
            root.SetActive(false);

            MatchManager.OnElimination += HandleElimination;
            SessionManager.OnSessionEnded += HandleSessionEnded;
            subscribed = true;
        }

        private void OnDestroy()
        {
            if (subscribed)
            {
                MatchManager.OnElimination -= HandleElimination;
                SessionManager.OnSessionEnded -= HandleSessionEnded;
            }
            if (_instance == this) _instance = null;
        }

        private void HandleSessionEnded(string message)
        {
            ClearLines();
        }

        private void HandleElimination(EliminationInfo info)
        {
            string victim = Colourise(info.victimName, info.victimRole);
            string text;
            if (info.killerKnown)
            {
                // Only the killer's team is told, so the killer is normally on the local player's side.
                PlayerRole killerRole = PlayerRole.Unassigned;
                PlayerNetworkState killer = PlayerNetworkState.Find(info.killerClientId);
                if (killer != null) killerRole = killer.Role;
                if (killerRole == PlayerRole.Unassigned)
                {
                    PlayerNetworkState local = PlayerNetworkState.Local;
                    if (local != null) killerRole = local.Role;
                }
                text = $"{Colourise(info.killerName, killerRole)}  eliminated  {victim}";
            }
            else
            {
                text = $"{victim}  was eliminated";
            }

            lines.Insert(0, new Line { text = text, time = Time.unscaledTime });
            if (lines.Count > MaxLines) lines.RemoveRange(MaxLines, lines.Count - MaxLines);
            dirty = true;
        }

        private static string Colourise(string playerName, PlayerRole role)
        {
            if (string.IsNullOrEmpty(playerName)) playerName = "Someone";
            Color colour;
            switch (role)
            {
                case PlayerRole.Police: colour = UIKit.PoliceColor; break;
                case PlayerRole.Assassin: colour = UIKit.AssassinColor; break;
                default: colour = UIKit.TextColor; break;
            }
            return $"<color=#{ColorUtility.ToHtmlStringRGB(colour)}><b>{playerName}</b></color>";
        }

        private void ClearLines()
        {
            if (lines.Count == 0) return;
            lines.Clear();
            dirty = true;
        }

        private void Update()
        {
            var mm = MatchManager.Instance;
            bool show = mm != null && mm.IsSpawned
                        && (mm.CurrentState == MatchState.CombatPhase || mm.CurrentState == MatchState.MatchEnd);

            if (!show)
            {
                // Lobby, a new round setting up, or no session: nothing from the last round carries over.
                ClearLines();
                if (root.activeSelf) root.SetActive(false);
                return;
            }

            float now = Time.unscaledTime;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                if (now - lines[i].time >= LineLifetime)
                {
                    lines.RemoveAt(i);
                    dirty = true;
                }
            }

            if (!root.activeSelf) root.SetActive(true);

            if (dirty)
            {
                dirty = false;
                for (int i = 0; i < rows.Count; i++)
                {
                    Row row = rows[i];
                    bool used = i < lines.Count;
                    if (row.rect.gameObject.activeSelf != used) row.rect.gameObject.SetActive(used);
                    if (!used) continue;

                    row.text.text = lines[i].text;
                    float width = Mathf.Min(MaxRowWidth, row.text.preferredWidth + RowPadding * 2f);
                    row.rect.sizeDelta = new Vector2(width, RowHeight);
                }
            }

            for (int i = 0; i < lines.Count && i < rows.Count; i++)
            {
                float remaining = LineLifetime - (now - lines[i].time);
                rows[i].group.alpha = Mathf.Clamp01(remaining / FadeDuration);
            }
        }

        private void BuildUI()
        {
            Canvas canvas = UIKit.CreateCanvas("Canvas_KillFeed", transform, 160, false);
            root = canvas.gameObject;

            Vector2 topLeft = new Vector2(0f, 1f);
            for (int i = 0; i < MaxLines; i++)
            {
                var background = UIKit.CreatePanel($"Line_{i}", root.transform, new Color(0.03f, 0.04f, 0.06f, 0.6f), false);
                RectTransform rect = UIKit.Place(background, topLeft,
                    new Vector2(24f, -24f - i * (RowHeight + RowSpacing)), new Vector2(MaxRowWidth, RowHeight));

                var group = background.gameObject.AddComponent<CanvasGroup>();
                group.interactable = false;
                group.blocksRaycasts = false;

                var text = UIKit.CreateText("Text", background.transform, string.Empty, 22f, TextAlignmentOptions.MidlineLeft);
                text.richText = true;
                text.textWrappingMode = TextWrappingModes.NoWrap;
                text.color = UIKit.TextDim;
                var textRect = UIKit.Stretch(text);
                textRect.offsetMin = new Vector2(RowPadding, 0f);
                textRect.offsetMax = new Vector2(-RowPadding, 0f);

                background.gameObject.SetActive(false);
                rows.Add(new Row { rect = rect, group = group, text = text });
            }
        }
    }
}
