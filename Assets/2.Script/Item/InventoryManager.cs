using UnityEngine;
using System.Collections.Generic;

public class InventoryManager : MonoBehaviour
{
    public Slot[] slots;
    private readonly Dictionary<int, ItemData.ItemType> pendingPickups = new Dictionary<int, ItemData.ItemType>();

    private void Start()
    {
        // Scene UI contains an editor sample item without a server item ID.
        NetworkClient network = NetworkClient.Instance;
        if (network == null || network.offlineMode || slots == null) return;
        foreach (Slot slot in slots)
            if (slot != null && slot.item != null && slot.ItemId == 0)
                slot.ClearSlot();
    }

    public bool TryReservePickup(int itemId, ItemData newItem)
    {
        if (slots == null || newItem == null || pendingPickups.ContainsKey(itemId)) return false;
        pendingPickups.Add(itemId, newItem.type);
        int freeSlots = 0;
        HashSet<ItemData.ItemType> occupied = new HashSet<ItemData.ItemType>();
        foreach (Slot slot in slots)
            if (slot != null)
            {
                if (slot.item == null) freeSlots++;
                else occupied.Add(slot.item.type);
            }
        HashSet<ItemData.ItemType> needed = new HashSet<ItemData.ItemType>();
        foreach (ItemData.ItemType type in pendingPickups.Values)
            if (!occupied.Contains(type)) needed.Add(type);
        if (freeSlots >= needed.Count) return true;
        pendingPickups.Remove(itemId);
        return false;
    }
    public void ReleasePickup(int itemId) { pendingPickups.Remove(itemId); }

    public void AddItem(ItemData newItem) { AddItem(newItem, 0); }

    public bool AddItem(ItemData newItem, int itemId)
    {
        if (newItem == null || slots == null)
            return false;

        if (newItem.type == ItemData.ItemType.Clue)
        {
            Debug.Log("�ܼ��� �κ��丮 ���Կ� ���� �ʽ��ϴ�.");
            return false;
        }

        foreach (Slot slot in slots)
            if (slot != null && slot.item != null && slot.item.type == newItem.type)
            {
                slot.PushItem(itemId);
                return true;
            }

        for (int i = 0; i < slots.Length; i++)
        {
            if (slots[i] != null && slots[i].item == null)
            {
                slots[i].SetItem(newItem, itemId);
                Debug.Log(newItem.itemName + "��(��) �κ��丮�� ���Խ��ϴ�.");
                return true;
            }
        }

        Debug.Log("�κ��丮�� ���� á���ϴ�!");
        return false;
    }

    public void ApplyItemUse(int itemId, bool accepted)
    {
        if (slots == null) return;
        foreach (Slot slot in slots)
        {
            if (slot == null || !slot.ContainsItemId(itemId)) continue;
            if (accepted) slot.ConfirmUse();
            else slot.CancelUse();
            return;
        }
    }

    public bool HasItemType(ItemData.ItemType type)
    {
        if (slots == null) return false;
        foreach (Slot slot in slots)
            if (slot != null && slot.item != null && slot.item.type == type)
                return true;
        return false;
    }

    public void UseItem(int slotIndex)
    {
        if (slots == null || slotIndex < 0 || slotIndex >= slots.Length || slots[slotIndex] == null)
            return;
        slots[slotIndex].OnClickSlot();
    }
}