using RLPlatform.Model;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RLPlatform.View
{
    /// <summary>
    /// Shows a Mastermind edit before it lands: the cells blink (red for spikes and digging, yellow for new ground) for the
    /// telegraph time, then a burst of pixels as the tiles change. Installed at runtime into levels with a <see cref="LevelEditHost"/>.
    /// </summary>
    public class EditWarningView : MonoBehaviour
    {
        private const float BlinkHz = 2f; // at most 3 Hz (photosensitivity); the shape cue below carries the meaning, not the flash
        private const float OutlineWidth = 1 / 18f; // one art pixel
        private static readonly Color Danger = new(1f, 0.25f, 0.2f, 0.55f), Build = new(1f, 0.85f, 0.2f, 0.55f);
        private LevelEditor _editor;
        private EpisodeManager _episode;
        private SpriteRenderer _box;      // the fill: hatched for dangerous edits, solid for build edits
        private GameObject _outline;      // build edits only: four thin bars around the fill
        private Transform[] _bars;
        private PendingEdit _shown;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            // Domain reload is off in the Editor: this runs again on every Play, so unsubscribe first or handlers pile up.
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            InstallInScene();
        }

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => InstallInScene();

        private static void InstallInScene()
        {
            if (Application.isBatchMode && !Application.isEditor) return;
            var host = FindAnyObjectByType<LevelEditHost>();
            if (host == null || host.GetComponent<EditWarningView>() != null) return;
            var view = host.gameObject.AddComponent<EditWarningView>();
            view._editor = host.Editor;
            view._episode = FindAnyObjectByType<EpisodeManager>();
        }

        private void Start()
        {
            _box = new GameObject("EditWarning").AddComponent<SpriteRenderer>();
            _box.sprite = PixelSprite.White;
            _box.sortingOrder = 15; // over tiles (the Player prefab is at 10, so this sits over a player sprite too; the Model keeps edits away from players)
            _box.enabled = false;
            _outline = new GameObject("EditWarningOutline");
            _bars = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                var bar = new GameObject("Bar").AddComponent<SpriteRenderer>();
                bar.sprite = PixelSprite.White;
                bar.sortingOrder = 16;
                bar.color = new Color(Build.r, Build.g, Build.b, 1f);
                bar.transform.SetParent(_outline.transform, false);
                _bars[i] = bar.transform;
            }
            _outline.SetActive(false);
            _editor.Telegraphed += Show;
            _editor.Applied += Landed;
            _editor.Cancelled += OnCancelled;
            if (_episode == null) _episode = FindAnyObjectByType<EpisodeManager>(); // explicit null check: never ??= on a Unity object
            if (_episode != null) _episode.Respawned += Hide; // LevelEditor.Reset clears Pending silently
            GamePause.Changed += OnPauseChanged;
        }

        private void OnDestroy()
        {
            GamePause.Changed -= OnPauseChanged; // static event: must go even when the editor is gone
            if (_episode != null) _episode.Respawned -= Hide;
            if (_editor == null) return;
            _editor.Telegraphed -= Show;
            _editor.Applied -= Landed;
            _editor.Cancelled -= OnCancelled;
        }

        private void OnCancelled(PendingEdit p, EditResult reason) => Hide();

        // The results card holds the pause without letting the player undo it: no stale warning over it. A normal pause keeps the box.
        private void OnPauseChanged(bool paused)
        {
            if (paused && !GamePause.UserCanToggle) Hide();
        }

        private void Show(PendingEdit p)
        {
            _shown = p;
            var a = p.WorldArea;
            var center = new Vector3(a.center.x, a.center.y, 0);
            bool build = p.Edit.Kind == EditKind.PlaceBlock;
            _box.transform.position = center;
            if (build) // solid fill + an outline
            {
                _box.drawMode = SpriteDrawMode.Simple;
                _box.sprite = PixelSprite.White;
                _box.transform.localScale = new Vector3(a.width, a.height, 1);
                _outline.transform.position = center;
                float w = a.width, h = a.height, t = OutlineWidth;
                Bar(0, new Vector2(0, (h - t) / 2), new Vector2(w, t));
                Bar(1, new Vector2(0, -(h - t) / 2), new Vector2(w, t));
                Bar(2, new Vector2(-(w - t) / 2, 0), new Vector2(t, h));
                Bar(3, new Vector2((w - t) / 2, 0), new Vector2(t, h));
            }
            else // diagonal hatch, tiled over the area
            {
                _box.sprite = PixelSprite.Hatch;
                _box.drawMode = SpriteDrawMode.Tiled;
                _box.size = new Vector2(a.width, a.height);
                _box.transform.localScale = Vector3.one;
            }
            _outline.SetActive(build);
            _box.color = build ? Build : Danger;
            _box.enabled = true;
            Sfx.Play(SoundBank.Pick(SoundBank.Shared?.UiBack), 0.6f, 0);
        }

        private void Landed(PendingEdit p)
        {
            Hide();
            var c = p.WorldArea.center;
            PixelBurst.Emit(c, new BurstSpec { Color = _box.color, Count = 16, Speed = 4, Spread = 360, Direction = Vector2.up, Gravity = -10, Life = 0.5f, Size = 2 / 18f });
            Sfx.Play(SoundBank.Pick(SoundBank.Shared?.Land), 0.8f);
            ScreenShake.Request(0.08f, 0.15f);
        }

        private void Bar(int i, Vector2 offset, Vector2 size)
        {
            _bars[i].localPosition = offset;
            _bars[i].localScale = new Vector3(size.x, size.y, 1);
        }

        private void Hide()
        {
            _shown = null;
            if (_box != null) _box.enabled = false;
            if (_outline != null) _outline.SetActive(false);
        }

        private void Update()
        {
            if (_shown == null) return;
            var c = _box.color;
            float pulse = Mathf.Sin(Time.time * BlinkHz * 2 * Mathf.PI) * 0.5f + 0.5f;
            // The hatch is the colour-independent cue for danger, so it never fades below half; the build fill may dip lower (its outline stays solid).
            c.a = _shown.Edit.Kind == EditKind.PlaceBlock ? pulse * 0.6f + 0.15f : pulse * 0.4f + 0.5f;
            _box.color = c;
        }
    }
}
