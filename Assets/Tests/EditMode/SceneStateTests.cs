using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// Стартовое состояние SampleScene (как она лежит на диске): в Edit Mode выключены все экраны и оверлеи (виден только фон камеры).
public class SceneStateTests
{
    const string ScenePath = "Assets/Scenes/SampleScene.unity";

    [UnityEngine.TestTools.UnityTest]
    public System.Collections.IEnumerator MonkHandAndChoiceUseTheRealCombatScene()
    {
        EditorSceneManager.OpenScene(ScenePath);
        yield return new UnityEngine.TestTools.EnterPlayMode();
        ScreenManager.Instance.ShowScreen(ScreenManager.Combat);
        var targetSelector = TargetSelectionManager.Instance;
        var combat = targetSelector.combatManager;
        var hand = HandManager.Instance;
        var player = new GameObject("Monk card test player").AddComponent<Player>();
        player.combatManager = combat;
        player.Init();
        combat.ResetForNewCombat(new System.Random(5));
        combat.SetPlayer(player);

        CardData Load(string id) => AssetDatabase.LoadAssetAtPath<CardData>("Assets/Data/Cards/Monk" + id + "_data.asset");
        Card Add(string id)
        {
            var instance = new CardInstance(Load(id));
            Assert.That(hand.TryAddToHand(instance), Is.True);
            return Enumerable.Range(0, HandManager.MaxHandSize)
                .Select(hand.GetCardInSlot).First(card => card != null && card.instance == instance);
        }
        void ResetHand()
        {
            hand.ClearHand();
            hand.deckManager.UseRunDeck(Enumerable.Range(0, 9).Select(_ => new CardInstance(Load("Strike"))).ToArray());
            hand.deckManager.StartCombat(new System.Random(1));
        }
        Card[] Cards() => Enumerable.Range(0, HandManager.MaxHandSize).Select(hand.GetCardInSlot).Where(card => card != null).ToArray();

        ResetHand();
        var old = Add("Guard");
        Add("Training_Upgraded").Play(null);
        Assert.That(Cards(), Has.Length.EqualTo(7));
        Assert.That(old.CastTime, Is.EqualTo(1));
        Assert.That(Cards().Count(card => card.CastTime == 0), Is.EqualTo(2));

        ResetHand();
        Add("LookAround").Play(null);
        Assert.That(Cards(), Has.Length.EqualTo(3));

        ResetHand();
        var enemy = new GameObject("Monk debuff test enemy").AddComponent<Enemy>();
        enemy.combatManager = combat;
        enemy.Init();
        combat.RegisterEnemies(new List<Enemy> { enemy });
        enemy.AddEffectStacks(StatusEffectType.Strength, -1);
        enemy.AddEffectStacks(StatusEffectType.Toughness, -1);
        enemy.AddEffectStacks(StatusEffectType.Weak, 1);
        enemy.ApplyStun(3);
        Add("FindWeaknesses").Play(enemy);
        Assert.That(Cards(), Has.Length.EqualTo(5));

        ResetHand();
        var source = Add("Source");
        int before = combat.CurrentTime;
        targetSelector.SelectCard(source);
        var overlay = ScreenManager.Instance.TopOverlay;
        Assert.That(overlay, Is.Not.Null);
        var options = overlay.GetComponentsInChildren<CardPreviewDisplay>();
        Assert.That(options, Has.Length.EqualTo(4));
        options[2].GetComponent<UnityEngine.UI.Button>().onClick.Invoke();
        Assert.That(combat.CurrentTime, Is.EqualTo(before + 1));
        for (int i = 0; i < 4; i++) combat.Wait();
        Assert.That(player.GetStacks(StatusEffectType.Water), Is.EqualTo(5));

        Object.Destroy(enemy.gameObject);
        Object.Destroy(player.gameObject);
        yield return new UnityEngine.TestTools.ExitPlayMode();
    }


    private static void WithScene(System.Action<Scene> check)
    {
        Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        try { check(scene); }
        finally { EditorSceneManager.CloseScene(scene, true); }
    }

    private static T[] All<T>(Scene scene) where T : Component
        => scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true)).ToArray();

    [Test]
    public void NoObjectIsBothScreenRootAndOverlayRoot()
    {
        WithScene(scene =>
        {
            var both = All<ScreenRoot>(scene).Where(s => s.GetComponent<OverlayRoot>() != null).Select(s => s.name).ToList();
            Assert.IsEmpty(both, "ScreenRoot и OverlayRoot на одном объекте: " + string.Join(", ", both));
        });
    }

    [Test]
    public void AllOverlayRootsAreSavedInactive()
    {
        WithScene(scene =>
        {
            var overlays = All<OverlayRoot>(scene);
            Assert.Greater(overlays.Length, 0);
            var active = overlays.Where(o => o.gameObject.activeSelf).Select(o => o.name).ToList();
            Assert.IsEmpty(active, "оверлеи включены в сцене: " + string.Join(", ", active));
        });
    }

    [Test]
    public void AllScreensAreSavedInactive()
    {
        WithScene(scene =>
        {
            var screens = All<ScreenRoot>(scene);
            Assert.Greater(screens.Length, 0);
            var active = screens.Where(s => s.gameObject.activeSelf).Select(s => s.screenId).ToList();
            Assert.IsEmpty(active, "в Edit Mode не должно быть видно ни одного экрана; включены: " + string.Join(", ", active));
        });
    }

    [Test]
    public void ScreenIdsAreUnique()
    {
        WithScene(scene =>
        {
            var ids = All<ScreenRoot>(scene).Select(s => s.screenId).ToList();
            CollectionAssert.AllItemsAreUnique(ids);
        });
    }

    [Test]
    public void RewardScreenIsWiredToMapManager()
    {
        WithScene(scene =>
        {
            var view = All<RewardScreen>(scene).Single();
            Assert.AreEqual(ScreenManager.Reward, view.GetComponent<ScreenRoot>().screenId);

            var manager = new SerializedObject(All<MapManager>(scene).Single());
            Assert.AreEqual(view, manager.FindProperty("rewardScreen").objectReferenceValue);

            var fields = new SerializedObject(view);
            foreach (var field in new[] { "continueButton", "amountText" })
                Assert.IsNotNull(fields.FindProperty(field).objectReferenceValue, field);
            Assert.IsNull(view.transform.Find("Panel/Total"));
        });
    }

    [Test]
    public void RunSidebarHasFourPileButtonsAndIsSavedInactive()
    {
        WithScene(scene =>
        {
            var sidebar = All<RunSidebar>(scene).Single();
            var map = All<MapManager>(scene).Single();
            Assert.IsFalse(sidebar.gameObject.activeSelf);
            Assert.AreEqual(sidebar, new SerializedObject(map).FindProperty("sidebar").objectReferenceValue);

            var buttons = All<DeckPileCountDisplay>(scene);
            CollectionAssert.AreEquivalent(
                new[] { PileKind.CharacterDeck, PileKind.Draw, PileKind.Discard, PileKind.Exhaust },
                buttons.Select(button => button.pile));
            Assert.IsTrue(buttons.All(button => button.transform.IsChildOf(sidebar.transform) &&
                button.deckManager == map.encounterManager.deckManager && button.screen != null));

            var combatPiles = new SerializedObject(sidebar).FindProperty("combatPiles").objectReferenceValue as GameObject;
            Assert.IsNotNull(combatPiles);
            Assert.IsFalse(combatPiles.activeSelf);
            foreach (var button in buttons)
                Assert.AreEqual(button.pile != PileKind.CharacterDeck, button.transform.IsChildOf(combatPiles.transform));
        });
    }
}
