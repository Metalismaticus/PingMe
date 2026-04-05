using Vintagestory.API.Client;
using Vintagestory.API.Common;
using System;
using System.Collections.Generic;
using System.Linq;

namespace PingMe
{
    /// <summary>
    /// Tracks item changes in player inventory and shows notifications
    /// </summary>
    public class ItemTracker
    {
        readonly ICoreClientAPI capi;
        readonly ToastManager toasts;
        readonly PingmeConfig config;

        readonly Dictionary<string, ItemSnapshot> previousSlots = new Dictionary<string, ItemSnapshot>();
        readonly Dictionary<string, int> pendingItems = new Dictionary<string, int>();
        
        const float AggregationWindowMs = 2500f; // 2.5 seconds to aggregate items
        const float DebounceMs = 350f; // 350ms debounce - needs to be long enough to capture both halves of a swap
        double lastChangeMs = 0;
        double lastSlotModifiedMs = 0;
        long? debounceCallbackId = null;
        long? aggregationCallbackId = null;

        bool isTracking = false;
        bool isInitialized = false; // Flag to ignore first check

        struct ItemSnapshot
        {
            public string ItemCode;
            public int StackSize;

            public ItemSnapshot(string code, int size)
            {
                ItemCode = code;
                StackSize = size;
            }
        }

        public ItemTracker(ICoreClientAPI capi, ToastManager toasts, PingmeConfig config)
        {
            this.capi = capi;
            this.toasts = toasts;
            this.config = config;
        }

        public void Start()
        {
            if (isTracking) return;
            
            try
            {
                var player = capi.World?.Player;
                if (player == null) return;

                var inv = player.InventoryManager;
                if (inv == null) return;

                isTracking = true;
                
                // Wait for everything to load, then capture snapshot and subscribe
                capi.Event.RegisterCallback((dt) =>
                {
                    // First capture the initial state
                    CaptureSnapshot();
                    
                    // Then subscribe to changes
                    foreach (var inventory in inv.Inventories.Values)
                    {
                        if (inventory != null)
                        {
                            inventory.SlotModified += OnSlotModified;
                        }
                    }
                    
                    isInitialized = true;
                }, 1000);
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[PingMe] Failed to start ItemTracker: {ex}");
            }
        }

        public void Stop()
        {
            if (!isTracking) return;

            try
            {
                var player = capi.World?.Player;
                if (player != null)
                {
                    var inv = player.InventoryManager;
                    if (inv != null)
                    {
                        foreach (var inventory in inv.Inventories.Values)
                        {
                            if (inventory != null)
                            {
                                inventory.SlotModified -= OnSlotModified;
                            }
                        }
                    }
                }

                if (aggregationCallbackId.HasValue)
                {
                    capi.Event.UnregisterCallback(aggregationCallbackId.Value);
                    aggregationCallbackId = null;
                }

                if (debounceCallbackId.HasValue)
                {
                    capi.Event.UnregisterCallback(debounceCallbackId.Value);
                    debounceCallbackId = null;
                }

                isTracking = false;
                previousSlots.Clear();
                pendingItems.Clear();
                capi.Logger.Debug("[PingMe] ItemTracker stopped");
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[PingMe] Error stopping ItemTracker: {ex}");
            }
        }

        void OnSlotModified(int slotId)
        {
            if (!config.ItemNotifications) return;

            try
            {
                var player = capi.World?.Player;
                if (player == null) return;

                var inv = player.InventoryManager;
                if (inv == null) return;

                // Find which inventory this slot belongs to
                ItemSlot? slot = null;
                IInventory? targetInventory = null;

                foreach (var inventory in inv.Inventories.Values)
                {
                    if (inventory != null && slotId >= 0 && slotId < inventory.Count)
                    {
                        var testSlot = inventory[slotId];
                        string testKey = $"{inventory.InventoryID}:{slotId}";
                        if (testSlot != null && (testSlot.Itemstack != null || previousSlots.ContainsKey(testKey)))
                        {
                            slot = testSlot;
                            targetInventory = inventory;
                            break;
                        }
                    }
                }

                if (slot == null || targetInventory == null) return;

                // Ignore character/equipment inventory changes
                string invId = targetInventory.InventoryID;
                if (invId.Contains("character") || invId.Contains("outfit"))
                {
                    return;
                }

                // Use debouncing: when moving items, SlotModified fires twice quickly
                // We delay checking until moves settle
                double now = capi.InWorldEllapsedMilliseconds;
                lastSlotModifiedMs = now;

                // Cancel previous debounce callback if any
                if (debounceCallbackId.HasValue)
                {
                    capi.Event.UnregisterCallback(debounceCallbackId.Value);
                    debounceCallbackId = null;
                }

                // Schedule a delayed check - restarts on every modification
                debounceCallbackId = capi.Event.RegisterCallback((dt) =>
                {
                    debounceCallbackId = null;
                    CheckInventoryChanges();
                }, (int)DebounceMs + 10);
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[PingMe] Error in OnSlotModified: {ex}");
            }
        }

        void CheckInventoryChanges()
        {
            try
            {
                var player = capi.World?.Player;
                if (player == null) return;

                var inv = player.InventoryManager;
                if (inv == null) return;

                // Calculate totals from old snapshot (including equipment)
                Dictionary<string, int> totalsBefore = new Dictionary<string, int>();
                foreach (var snap in previousSlots.Values)
                {
                    if (!string.IsNullOrEmpty(snap.ItemCode))
                    {
                        if (totalsBefore.ContainsKey(snap.ItemCode))
                            totalsBefore[snap.ItemCode] += snap.StackSize;
                        else
                            totalsBefore[snap.ItemCode] = snap.StackSize;
                    }
                }

                // Build new snapshot WITHOUT clearing the old one first
                Dictionary<string, ItemSnapshot> newSnapshot = new Dictionary<string, ItemSnapshot>();
                Dictionary<string, int> totalsAfter = new Dictionary<string, int>();

                foreach (var inventory in inv.Inventories.Values)
                {
                    if (inventory == null) continue;
                    
                    // Skip equipment inventories (same as CaptureSnapshot)
                    string checkInvId = inventory.InventoryID;
                    if (checkInvId.Contains("character") || checkInvId.Contains("outfit"))
                        continue;

                    for (int i = 0; i < inventory.Count; i++)
                    {
                        var slot = inventory[i];
                        if (slot?.Itemstack != null)
                        {
                            string slotKey = $"{inventory.InventoryID}:{i}";
                            string code = slot.Itemstack.Collectible?.Code?.ToString() ?? "";
                            int size = slot.Itemstack.StackSize;

                            if (!string.IsNullOrEmpty(code) && size > 0)
                            {
                                newSnapshot[slotKey] = new ItemSnapshot(code, size);
                                
                                if (totalsAfter.ContainsKey(code))
                                    totalsAfter[code] += size;
                                else
                                    totalsAfter[code] = size;
                            }
                        }
                    }
                }

                // Skip notification check if not yet initialized (first check after startup)
                if (!isInitialized)
                {
                    // Just update snapshot without notifications
                    previousSlots.Clear();
                    foreach (var kvp in newSnapshot)
                    {
                        previousSlots[kvp.Key] = kvp.Value;
                    }
                    return;
                }

                // Find ONLY items that increased (not decreased)
                HashSet<string> checkedItems = new HashSet<string>();
                checkedItems.UnionWith(totalsBefore.Keys);
                checkedItems.UnionWith(totalsAfter.Keys);

                foreach (var itemCode in checkedItems)
                {
                    int beforeCount = totalsBefore.ContainsKey(itemCode) ? totalsBefore[itemCode] : 0;
                    int afterCount = totalsAfter.ContainsKey(itemCode) ? totalsAfter[itemCode] : 0;

                    // Only notify on INCREASE (pickup), ignore decrease (equip/use/drop)
                    if (afterCount > beforeCount)
                    {
                        int gained = afterCount - beforeCount;
                        AddPendingItem(itemCode, gained);
                    }
                }

                // Update snapshot after comparisons are done
                previousSlots.Clear();
                foreach (var kvp in newSnapshot)
                {
                    previousSlots[kvp.Key] = kvp.Value;
                }
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[PingMe] Error in CheckInventoryChanges: {ex}");
            }
        }

        void AddPendingItem(string itemCode, int quantity)
        {
            if (string.IsNullOrEmpty(itemCode) || quantity <= 0) return;

            double now = capi.InWorldEllapsedMilliseconds;

            // Add to pending
            if (pendingItems.ContainsKey(itemCode))
            {
                pendingItems[itemCode] += quantity;
            }
            else
            {
                pendingItems[itemCode] = quantity;
            }

            lastChangeMs = now;

            // Schedule notification if not already scheduled
            if (!aggregationCallbackId.HasValue)
            {
                aggregationCallbackId = capi.Event.RegisterCallback(dt =>
                {
                    ShowPendingNotifications();
                }, (int)AggregationWindowMs);
            }
        }

        void ShowPendingNotifications()
        {
            aggregationCallbackId = null;

            if (pendingItems.Count == 0) return;

            try
            {
                // Group items and create notification text
                var lines = new List<string>();
                
                foreach (var kvp in pendingItems.OrderBy(x => x.Key))
                {
                    string itemName = GetItemDisplayName(kvp.Key);
                    lines.Add($"{itemName} x{kvp.Value}");
                }

                string notification = string.Join("\n", lines);
                
                // Show toast without sound
                toasts.EnqueueItemNotification("Received items:", notification);

                pendingItems.Clear();
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[PingMe] Error showing pending notifications: {ex}");
            }
        }

        string GetItemDisplayName(string itemCode)
        {
            try
            {
                var loc = new AssetLocation(itemCode);
                
                // Try to get the item
                var item = capi.World.GetItem(loc);
                if (item != null)
                {
                    return item.GetHeldItemName(new ItemStack(item)) ?? itemCode;
                }

                // Try to get the block
                var block = capi.World.GetBlock(loc);
                if (block != null)
                {
                    return block.GetHeldItemName(new ItemStack(block)) ?? itemCode;
                }
            }
            catch { }

            // Fallback to code
            return itemCode.Split(':').LastOrDefault() ?? itemCode;
        }

        void CaptureSnapshot()
        {
            try
            {
                previousSlots.Clear();

                var player = capi.World?.Player;
                if (player == null) return;

                var inv = player.InventoryManager;
                if (inv == null) return;

                foreach (var inventory in inv.Inventories.Values)
                {
                    if (inventory == null) continue;

                    // Ignore equipment inventories
                    string invId = inventory.InventoryID;
                    if (invId.Contains("character") || invId.Contains("outfit"))
                        continue;

                    for (int i = 0; i < inventory.Count; i++)
                    {
                        var slot = inventory[i];
                        if (slot?.Itemstack != null)
                        {
                            string slotKey = $"{inventory.InventoryID}:{i}";
                            string code = slot.Itemstack.Collectible?.Code?.ToString() ?? "";
                            int size = slot.Itemstack.StackSize;

                            if (!string.IsNullOrEmpty(code) && size > 0)
                            {
                                previousSlots[slotKey] = new ItemSnapshot(code, size);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                capi.Logger.Error($"[PingMe] Error capturing snapshot: {ex}");
            }
        }
    }
}