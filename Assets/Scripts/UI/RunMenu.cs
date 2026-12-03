using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class RunMenu : MonoBehaviour
{
    [SerializeField] private GameObject mainPanel;
    [SerializeField] private GameObject characterPanel;
    [SerializeField] private GameObject pauseOverlay;
    [SerializeField] private GameObject pageOverlay;
    [SerializeField] private Button startButton;
    [SerializeField] private Button continueButton;
    [SerializeField] private Button monkButton;
    [SerializeField] private Button warlockButton;
    [SerializeField] private GameObject warlockLocked;
    [SerializeField] private Button backFromCharacters;
    [SerializeField] private Button mainSettings;
    [SerializeField] private Button mainLibrary;
    [SerializeField] private Button exitButton;
    [SerializeField] private Button pauseSettings;
    [SerializeField] private Button pauseLibrary;
    [SerializeField] private Button abandonButton;
    [SerializeField] private Button saveExitButton;
    [SerializeField] private Button pauseBackdrop;
    [SerializeField] private Button backFromPage;
    [SerializeField] private TMP_Text pageName;
    [SerializeField] private TMP_Text saveStatus;

    private MapManager map;
    private System.Action retryAutosave;

    public bool IsPaused => ScreenManager.Instance.IsOverlayOpen(pauseOverlay);

    public void Attach(MapManager manager)
    {
        map = manager;
        startButton.onClick.AddListener(ShowCharacters);
        continueButton.onClick.AddListener(() => map.ContinueRun());
        monkButton.onClick.AddListener(() => map.StartCharacter(false));
        warlockButton.onClick.AddListener(() => map.StartCharacter(true));
        backFromCharacters.onClick.AddListener(() => map.ShowMainMenu());
        mainSettings.onClick.AddListener(() => OpenPage("ui.menu.settings"));
        mainLibrary.onClick.AddListener(() => OpenPage("ui.menu.library"));
        pauseSettings.onClick.AddListener(() => OpenPage("ui.menu.settings"));
        pauseLibrary.onClick.AddListener(() => OpenPage("ui.menu.library"));
        exitButton.onClick.AddListener(Quit);
        saveExitButton.onClick.AddListener(Quit);
        abandonButton.onClick.AddListener(() => map.AbandonRun());
        pauseBackdrop.onClick.AddListener(() => ScreenManager.Instance.CloseOverlay(pauseOverlay));
        backFromPage.onClick.AddListener(() =>
        {
            if (retryAutosave != null) retryAutosave();
            else ScreenManager.Instance.CloseOverlay(pageOverlay);
        });
    }

    public void ShowMain(bool available, bool invalid, bool cleanupPending = false)
    {
        mainPanel.SetActive(true);
        characterPanel.SetActive(false);
        var caption = continueButton.GetComponentInChildren<LocalizedText>(true);
        caption.locKey = cleanupPending ? "ui.menu.retryCleanup" : "ui.menu.continue";
        caption.GetComponent<TMP_Text>().text = Loc.Get(caption.locKey);
        continueButton.interactable = available || cleanupPending;
        startButton.interactable = !cleanupPending;
        exitButton.interactable = !cleanupPending;
        saveStatus.gameObject.SetActive(invalid || cleanupPending);
        saveStatus.text = Loc.Get(cleanupPending ? "ui.menu.cleanupFailed" : "ui.menu.saveUnavailable");
        if (cleanupPending) continueButton.Select();
        else startButton.Select();
    }

    internal void ShowAutosaveError(System.Action retry)
    {
        retryAutosave = retry;
        OpenPage("ui.menu.autosaveFailed");
    }

    internal void CloseAutosaveError()
    {
        if (retryAutosave == null) return;
        retryAutosave = null;
        ScreenManager.Instance.CloseOverlay(pageOverlay);
    }

    public void TogglePause()
    {
        if (map.RunState == null) return;
        if (IsPaused)
        {
            ScreenManager.Instance.CloseOverlay(pauseOverlay);
            return;
        }
        if (ScreenManager.Instance.HasOverlay) return;

        if (TargetSelectionManager.Instance != null) TargetSelectionManager.Instance.CancelSelection();
        ScreenManager.Instance.OpenOverlay(pauseOverlay);
        pauseSettings.Select();
    }

    private void ShowCharacters()
    {
        mainPanel.SetActive(false);
        characterPanel.SetActive(true);
        bool unlocked = map.WarlockUnlocked;
        warlockButton.gameObject.SetActive(unlocked);
        warlockLocked.SetActive(!unlocked);
        monkButton.Select();
    }

    private void OpenPage(string key)
    {
        pageName.text = Loc.Get(key);
        var label = backFromPage.GetComponentInChildren<LocalizedText>(true);
        label.locKey = retryAutosave != null ? "ui.menu.retryAutosave" : "ui.menu.back";
        label.GetComponent<TMP_Text>().text = Loc.Get(label.locKey);
        ScreenManager.Instance.OpenOverlay(pageOverlay);
        backFromPage.Select();
    }

    private static void Quit() => Application.Quit();
}
