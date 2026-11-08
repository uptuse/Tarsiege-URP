using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

[DisallowMultipleComponent]
public sealed class StartupPresentationDirector : MonoBehaviour
{
    [SerializeField] private StartupPresentationActor[] actors = Array.Empty<StartupPresentationActor>();
    [SerializeField] private Transform[] weaponSockets = Array.Empty<Transform>();
    [SerializeField] private GameObject[] weaponPrefabs = Array.Empty<GameObject>();
    [SerializeField] private string[] armorLabels = Array.Empty<string>();
    [SerializeField] private RectTransform[] armorHitZones = Array.Empty<RectTransform>();
    [SerializeField] private Text[] armorSlotLabels = Array.Empty<Text>();
    [SerializeField] private Image[] armorSlotIndicators = Array.Empty<Image>();
    [SerializeField] private Text selectedLabel;
    [SerializeField] private Text statusLabel;
    [SerializeField] private Text frameCounterLabel;
    [SerializeField] private Light selectionLight;
    [SerializeField] private Color forgeSelectionColor = new Color(1f, 0.42f, 0.17f);
    [SerializeField] private Color galeSelectionColor = new Color(0.15f, 0.85f, 0.51f);
    [SerializeField] private Vector3 selectionLightOffset = new Vector3(0f, 1.85f, -1.05f);
    [SerializeField, Min(0.1f)] private float targetWeaponLength = 1.05f;
    [SerializeField, Min(1f)] private float autoAdvanceSeconds = 7f;
    [SerializeField] private bool autoAdvance = true;
    [SerializeField] private int selectedIndex;
    [SerializeField] private int randomSeed;

    private readonly List<GameObject> spawnedWeapons = new List<GameObject>();
    private string[] assignedWeaponNames = Array.Empty<string>();
    private float nextAdvance;

    private void Start()
    {
        if (randomSeed == 0)
            randomSeed = Environment.TickCount;

        RandomizeWeapons(randomSeed);
        Select(selectedIndex);
        nextAdvance = Time.unscaledTime + autoAdvanceSeconds;
    }

    private void Update()
    {
        if (actors.Length == 0)
        {
            UpdateSelectionLight();
            return;
        }

        int direction = 0;
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        float scroll = mouse != null ? mouse.scroll.ReadValue().y : 0f;
        if (keyboard != null && keyboard.rKey.wasPressedThisFrame)
        {
            randomSeed = Environment.TickCount;
            RandomizeWeapons(randomSeed);
            nextAdvance = Time.unscaledTime + autoAdvanceSeconds;
        }

        if (mouse != null && mouse.leftButton.wasPressedThisFrame)
            SelectPointerTarget(mouse.position.ReadValue());

        if ((keyboard != null && (keyboard.leftArrowKey.wasPressedThisFrame || keyboard.aKey.wasPressedThisFrame)) || scroll > 0.1f)
            direction = -1;
        else if ((keyboard != null && (keyboard.rightArrowKey.wasPressedThisFrame || keyboard.dKey.wasPressedThisFrame)) || scroll < -0.1f)
            direction = 1;

        if (direction != 0)
        {
            Select((selectedIndex + direction + actors.Length) % actors.Length);
            nextAdvance = Time.unscaledTime + autoAdvanceSeconds;
        }
        else if (autoAdvance && Time.unscaledTime >= nextAdvance)
        {
            Select((selectedIndex + 1) % actors.Length);
            nextAdvance = Time.unscaledTime + autoAdvanceSeconds;
        }

        UpdateSelectionLight();
    }

    public void Select(int index)
    {
        if (actors.Length == 0)
            return;

        selectedIndex = Mathf.Clamp(index, 0, actors.Length - 1);
        for (int i = 0; i < actors.Length; i++)
            if (actors[i] != null)
                actors[i].SetSelected(i == selectedIndex);

        if (selectedLabel != null && selectedIndex < armorLabels.Length)
            selectedLabel.text = armorLabels[selectedIndex];

        if (frameCounterLabel != null)
            frameCounterLabel.text = (selectedIndex + 1).ToString("00") + "  /  " + actors.Length.ToString("00");

        Color selectedColor = selectedIndex <= 2 ? forgeSelectionColor : galeSelectionColor;
        for (int i = 0; i < armorSlotLabels.Length; i++)
            if (armorSlotLabels[i] != null)
            {
                Color factionColor = i <= 2 ? forgeSelectionColor : galeSelectionColor;
                armorSlotLabels[i].color = i == selectedIndex
                    ? new Color(0.94f, 0.98f, 1f, 1f)
                    : Color.Lerp(new Color(0.26f, 0.36f, 0.4f, 0.78f), factionColor, 0.24f);
            }
        for (int i = 0; i < armorSlotIndicators.Length; i++)
            if (armorSlotIndicators[i] != null)
            {
                Color factionColor = i <= 2 ? forgeSelectionColor : galeSelectionColor;
                armorSlotIndicators[i].color = i == selectedIndex
                    ? selectedColor
                    : new Color(factionColor.r, factionColor.g, factionColor.b, 0.24f);
            }

        if (selectionLight != null)
            selectionLight.color = selectedIndex <= 2 ? forgeSelectionColor : galeSelectionColor;

        UpdateWeaponVisibility();
    }

    private void SelectPointerTarget(Vector2 screenPoint)
    {
        for (int i = 0; i < armorHitZones.Length && i < actors.Length; i++)
        {
            RectTransform hitZone = armorHitZones[i];
            if (hitZone != null && RectTransformUtility.RectangleContainsScreenPoint(hitZone, screenPoint))
            {
                Select(i);
                nextAdvance = Time.unscaledTime + autoAdvanceSeconds;
                return;
            }
        }
    }

    public void RandomizeWeapons(int seed)
    {
        ClearWeapons();
        if (weaponPrefabs.Length == 0 || weaponSockets.Length == 0)
            return;

        var order = new List<int>(weaponPrefabs.Length);
        for (int i = 0; i < weaponPrefabs.Length; i++)
            if (weaponPrefabs[i] != null)
                order.Add(i);

        var random = new System.Random(seed);
        assignedWeaponNames = new string[weaponSockets.Length];
        for (int i = order.Count - 1; i > 0; i--)
        {
            int swap = random.Next(i + 1);
            (order[i], order[swap]) = (order[swap], order[i]);
        }

        for (int i = 0; i < weaponSockets.Length && order.Count > 0; i++)
        {
            Transform socket = weaponSockets[i];
            if (socket == null)
                continue;

            GameObject prefab = weaponPrefabs[order[i % order.Count]];
            GameObject instance = Instantiate(prefab, socket);
            instance.name = "Randomized Weapon // " + prefab.name;
            instance.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            NormalizeWeapon(instance);
            StartupWeaponDisplay display = instance.AddComponent<StartupWeaponDisplay>();
            display.phase = i / (float)Mathf.Max(1, weaponSockets.Length);
            spawnedWeapons.Add(instance);
            assignedWeaponNames[i] = GetPublicWeaponName(prefab.name);
        }

        UpdateWeaponVisibility();
    }

    private void NormalizeWeapon(GameObject weapon)
    {
        Renderer[] renderers = weapon.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0)
            return;

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);

        float longest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
        if (longest > 0.001f)
            weapon.transform.localScale *= targetWeaponLength / longest;

        renderers = weapon.GetComponentsInChildren<Renderer>(true);
        bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        weapon.transform.position += weapon.transform.parent.position - bounds.center;
    }

    private void UpdateWeaponVisibility()
    {
        for (int i = 0; i < spawnedWeapons.Count; i++)
            if (spawnedWeapons[i] != null)
                spawnedWeapons[i].SetActive(i == selectedIndex);

        if (statusLabel != null && selectedIndex < assignedWeaponNames.Length && !string.IsNullOrEmpty(assignedWeaponNames[selectedIndex]))
            statusLabel.text = "A / D  OR CLICK  SELECT FRAME     •     R  REROLL     •     " + assignedWeaponNames[selectedIndex];
    }

    private static string GetPublicWeaponName(string sourceName)
    {
        string key = sourceName.ToLowerInvariant();
        if (key.Contains("spinfusor")) return "DISC LAUNCHER";
        if (key.Contains("chaingun")) return "CHAIN CANNON";
        if (key.Contains("mortar")) return "SIEGE MORTAR";
        if (key.Contains("grenade")) return "GRENADE LAUNCHER";
        return sourceName.Replace("-edited", string.Empty).Replace('-', ' ').ToUpperInvariant();
    }

    private void UpdateSelectionLight()
    {
        if (selectionLight == null || selectedIndex < 0 || selectedIndex >= actors.Length || actors[selectedIndex] == null)
            return;

        Vector3 target = actors[selectedIndex].transform.position + selectionLightOffset;
        selectionLight.transform.position = Vector3.Lerp(selectionLight.transform.position, target, 1f - Mathf.Exp(-8f * Time.unscaledDeltaTime));
    }

    private void ClearWeapons()
    {
        for (int i = spawnedWeapons.Count - 1; i >= 0; i--)
            if (spawnedWeapons[i] != null)
                Destroy(spawnedWeapons[i]);
        spawnedWeapons.Clear();
    }
}
