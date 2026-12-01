using NUnit.Framework;
using UnityEditor;
using UnityEngine;

public class CardInstanceTests
{
    CardData baseData;
    CardData upgradedData;

    [SetUp]
    public void SetUp()
    {
        baseData = ScriptableObject.CreateInstance<CardData>();
        upgradedData = ScriptableObject.CreateInstance<CardData>();

        baseData.properties = CardPropertyFlags.Exhaust;
        baseData.upgradedVersion = upgradedData;
    }

    [TearDown]
    public void TearDown()
    {
        if (baseData != null)
            Object.DestroyImmediate(baseData);

        if (upgradedData != null)
            Object.DestroyImmediate(upgradedData);
    }

    [Test]
    public void CreateCopy_PreservesDataAndInstanceProperties()
    {
        var original = new CardInstance(baseData);
        original.instanceProperties = CardPropertyFlags.FrontOfDraw;

        var copy = original.CreateCopy();

        Assert.AreSame(baseData, copy.data);
        Assert.AreEqual(original.instanceProperties, copy.instanceProperties);
        Assert.AreEqual(original.EffectiveProperties, copy.EffectiveProperties);
    }

    [Test]
    public void CreateCopy_ChangesDoNotAffectOriginal()
    {
        var original = new CardInstance(baseData);
        var copy = original.CreateCopy();

        copy.instanceProperties = CardPropertyFlags.FrontOfDraw;

        Assert.AreEqual(CardPropertyFlags.None, original.instanceProperties);
        Assert.AreEqual(CardPropertyFlags.FrontOfDraw, copy.instanceProperties);
    }

    [Test]
    public void TryUpgrade_ChangesOnlyThisInstance()
    {
        var original = new CardInstance(baseData);
        var anotherCopy = new CardInstance(baseData);
        original.instanceProperties = CardPropertyFlags.FrontOfDraw;

        Assert.IsTrue(original.CanUpgrade);
        Assert.IsTrue(original.TryUpgrade());

        Assert.AreSame(upgradedData, original.data);
        Assert.AreSame(baseData, anotherCopy.data);
        Assert.AreSame(upgradedData, baseData.upgradedVersion);
        Assert.AreEqual(CardPropertyFlags.FrontOfDraw, original.instanceProperties);
        Assert.IsFalse(original.TryUpgrade());
    }

    [Test]
    public void DerivedData_InheritsFieldsAndAllowsZeroAndEmptyOverrides()
    {
        baseData.timeCostSeconds = 3;
        baseData.drawCardsOnPlay = 2;
        baseData.instantActions.Add(new InstantActionEntry { amount = 16 });

        var serialized = new SerializedObject(upgradedData);
        serialized.FindProperty("baseVersion").objectReferenceValue = baseData;
        serialized.FindProperty("overrides").intValue =
            (int)(CardData.UpgradeFields.DrawCards | CardData.UpgradeFields.InstantActions);
        serialized.ApplyModifiedPropertiesWithoutUndo();

        var card = new CardInstance(baseData);
        Assert.IsTrue(card.TryUpgrade());
        Assert.AreEqual(3, card.data.timeCostSeconds);
        Assert.AreEqual(0, card.data.drawCardsOnPlay);
        Assert.IsEmpty(card.data.instantActions);
        Assert.AreEqual(1, baseData.instantActions.Count);
        Assert.AreEqual(CardPropertyFlags.Exhaust, card.EffectiveProperties);

        baseData.timeCostSeconds = 2;
        Assert.AreEqual(2, card.data.timeCostSeconds);
    }

    [Test]
    public void TryUpgrade_RejectsSelfLinkAndChain()
    {
        var card = new CardInstance(baseData);
        baseData.upgradedVersion = baseData;
        Assert.IsFalse(card.TryUpgrade());

        baseData.upgradedVersion = upgradedData;
        upgradedData.upgradedVersion = baseData;
        Assert.IsFalse(card.TryUpgrade());
        Assert.AreSame(baseData, card.data);
    }

    [Test]
    public void TryUpgrade_ReturnsFalseWhenNoUpgradeExists()
    {
        upgradedData.upgradedVersion = null;

        var instance = new CardInstance(upgradedData);

        Assert.IsFalse(instance.CanUpgrade);
        Assert.IsFalse(instance.TryUpgrade());
        Assert.AreSame(upgradedData, instance.data);
    }

    [Test]
    public void EffectiveProperties_CombinesBaseAndInstanceProperties()
    {
        var instance = new CardInstance(baseData);
        instance.instanceProperties = CardPropertyFlags.FrontOfDraw;

        Assert.AreEqual(
            CardPropertyFlags.Exhaust | CardPropertyFlags.FrontOfDraw,
            instance.EffectiveProperties
        );
    }
}
