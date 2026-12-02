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
        backFromPage.onClick.AddListener(() => ScreenManager.Instance.CloseOverlay(pageOverlay));
    }

    public void ShowMain(bool available, bool invalid)
    {
        mainPanel.SetActive(true);
        characterPanel.SetActive(false);
        continueButton.interactable = available;
        saveStatus.gameObject.SetActive(invalid);
        saveStatus.text = Loc.Get("ui.menu.saveUnavailable");
        startButton.Select();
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
        ScreenManager.Instance.OpenOverlay(pageOverlay);
        backFromPage.Select();
    }

    private static void Quit() => Application.Quit();
}
