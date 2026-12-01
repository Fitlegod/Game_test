using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class RewardScreen : MonoBehaviour
{
    public Button continueButton;
    [SerializeField] private TMP_Text amountText;
    [SerializeField] private TMP_Text totalText;

    public void Show(int amount, long total)
    {
        amountText.text = Loc.Format("ui.reward.amount", amount);
        totalText.text = Loc.Format("ui.reward.total", total);
    }
}
