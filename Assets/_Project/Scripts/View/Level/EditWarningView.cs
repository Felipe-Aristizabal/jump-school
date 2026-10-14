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
        private const float BlinkHz = 6f;
        private static readonly Color Danger = new(1f, 0.25f, 0.2f, 0.55f), Build = new(1f, 0.85f, 0.2f, 0.55f);
        private LevelEditor _editor;
        private SpriteRenderer _box;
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
            host.gameObject.AddComponent<EditWarningView>()._editor = host.Editor;
        }

        private void Start()
        {
            _box = new GameObject("EditWarning").AddComponent<SpriteRenderer>();
            _box.sprite = PixelSprite.White;
            _box.sortingOrder = 15; // over tiles, under players
            _box.enabled = false;
            _editor.Telegraphed += Show;
            _editor.Applied += Landed;
            _editor.Cancelled += (_, _) => Hide();
        }

        private void OnDestroy()
        {
            if (_editor == null) return;
            _editor.Telegraphed -= Show;
            _editor.Applied -= Landed;
        }

        private void Show(PendingEdit p)
        {
            _shown = p;
            var a = p.WorldArea;
            _box.transform.position = new Vector3(a.center.x, a.center.y, 0);
            _box.transform.localScale = new Vector3(a.width, a.height, 1);
            _box.color = p.Edit.Kind == EditKind.PlaceBlock ? Build : Danger;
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

        private void Hide()
        {
            _shown = null;
            if (_box != null) _box.enabled = false;
        }

        private void Update()
        {
            if (_shown == null) return;
            var c = _box.color;
            c.a = (Mathf.Sin(Time.time * BlinkHz * 2 * Mathf.PI) * 0.5f + 0.5f) * 0.6f + 0.15f;
            _box.color = c;
        }
    }
}
