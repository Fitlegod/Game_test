using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(fileName = "NewCharacter", menuName = "Run/Character")]
public class RunCharacterData : ScriptableObject
{
    public string id;
    public string nameKey;
    public int startingHP;
    public int startingPurpurus;
    public bool requiresUnlock;
    public GameObject playerPrefab;
    public Sprite handFrame;
    public List<CardData> startingDeck = new List<CardData>();
    public CardLibrary rewardLibrary;
    public List<CardData> legacyCards = new List<CardData>();
}
