/*
 * Copyright (c) 2026 bud3699
 * All rights reserved. 
 * This code is provided for inspection only. 
 * Modification, redistribution, and AI training are strictly prohibited.
 */

using HarmonyLib;
using UnityEngine;
using System.Collections;

[HarmonyPatch(typeof(MapRoomScreen), nameof(MapRoomScreen.HandleInput))]
public static class MapRoomScanner_HandleInput_Patch
{
    private static bool isScanning = false;
    private static Coroutine scanCoroutine = null;

    private static VFXOverlayMaterial scanFX = null;
    private static Material scanMaterialCircuitFX = null;
    private static Material scanMaterialOrganicFX = null;

    private static GameObject lastValidTarget = null;
    private static float lastValidTime = 0f;
    private const float targetGraceTime = 0.15f;

    private static float scanProgress = 0f;
    private static string currentScanName = "";

    private static GameObject connecting = null;

    private static ScannerTool cachedScannerTool;

    private static string cachedScanText = "";
    private static int lastPercent = -1;

    [HarmonyPostfix]
    public static void Postfix(MapRoomScreen __instance)
    {
        if (IsWaitingForCamera())
            return;

        MapRoomCamera cam = __instance.GetCurrentCamera();
        if (cam == null || HandReticle.main == null)
            return;

        Transform camTransform = cam.transform;

        RaycastHit hit;
        GameObject hitObject = null;
        bool isLookingAtValid = false;

        if (Physics.Raycast(camTransform.position, camTransform.forward, out hit, 3f))
        {
            hitObject = hit.collider.attachedRigidbody
                ? hit.collider.attachedRigidbody.gameObject
                : hit.collider.gameObject;

            if (TryGetScanTarget(hitObject, out PDAScanner.ScanTarget tempTarget) &&
                PDAScanner.CanScan(tempTarget) == PDAScanner.Result.Scan)
            {
                isLookingAtValid = true;
                lastValidTarget = hitObject;
                lastValidTime = Time.time;
            }
        }

        bool recentlyValid =
            lastValidTarget != null &&
            (Time.time - lastValidTime) <= targetGraceTime;

        bool showHoverUI = (isLookingAtValid || recentlyValid) && !isScanning;
        bool shouldShowScanning = isScanning;

        if (showHoverUI && hitObject != null)
        {
            if (TryGetScanTarget(hitObject, out PDAScanner.ScanTarget scanTarget))
            {
                if (PDAScanner.CanScan(scanTarget) == PDAScanner.Result.Scan)
                {
                    string displayName = Language.main.Get(scanTarget.techType);
                    bool alreadyScanned = PDAScanner.ContainsCompleteEntry(scanTarget.techType);

                    string label = alreadyScanned
                        ? $"{displayName} (Already scanned)"
                        : $"Scan {displayName}";

                    HandReticle.main.SetText(
                        HandReticle.TextType.Hand,
                        label,
                        true,
                        alreadyScanned ? GameInput.Button.None : GameInput.Button.LeftHand
                    );
                }
            }
        }


        if (shouldShowScanning)
        {
            int percent = Mathf.Clamp(Mathf.RoundToInt(scanProgress * 100f), 0, 100);

            if (percent != lastPercent)
            {
                cachedScanText = currentScanName + " - " + percent + "%";
                lastPercent = percent;
            }

            HandReticle.main.SetText(
                HandReticle.TextType.Hand,
                cachedScanText,
                true,
                GameInput.Button.None
            );

            HandReticle.main.SetIcon(HandReticle.IconType.Hand, 1f);
        }

        if (GameInput.GetButtonDown(GameInput.Button.LeftHand) && !isScanning)
        {
            GameObject targetToScan = GetCurrentScanTarget(hitObject);

            if (targetToScan == null)
            {
                ErrorMessage.AddMessage("Nothing to scan");
                return;
            }

            if (!TryGetScanTarget(targetToScan, out PDAScanner.ScanTarget scanTarget))
            {
                ErrorMessage.AddMessage("Nothing to scan");
                return;
            }

            if (IsAlreadyFullyScanned(scanTarget))
            {
                ErrorMessage.AddMessage("Already scanned");
                return;
            }

            if (PDAScanner.CanScan(scanTarget) != PDAScanner.Result.Scan)
            {
                ErrorMessage.AddMessage("Cannot scan this");
                return;
            }

            PDAScanner.scanTarget = scanTarget;

            currentScanName = Language.main.Get(scanTarget.techType);
            if (string.IsNullOrEmpty(currentScanName))
                currentScanName = "Unknown";

            if (scanMaterialCircuitFX == null)
                InitializeScanMaterials();

            if (scanCoroutine != null)
                __instance.StopCoroutine(scanCoroutine);

            scanCoroutine = __instance.StartCoroutine(PerformScan());
        }

        if (GameInput.GetButtonUp(GameInput.Button.LeftHand) && isScanning)
        {
            if (scanCoroutine != null)
            {
                __instance.StopCoroutine(scanCoroutine);
                scanCoroutine = null;
            }

            isScanning = false;
            StopScanFX();

            if (PDAScanner.scanTarget.gameObject != null)
                PDAScanner.scanTarget.Invalidate();
        }
    }

    private static IEnumerator PerformScan()
    {
        isScanning = true;

        if (PDAScanner.scanTarget.gameObject != null)
            PlayScanFX();

        PDAScanner.Result result = PDAScanner.Result.Scan;

        while (isScanning && result == PDAScanner.Result.Scan)
        {
            try
            {
                if (PDAScanner.scanTarget.gameObject == null)
                    break;

                result = PDAScanner.Scan();
                scanProgress = PDAScanner.scanTarget.progress;
            }
            catch (System.Exception e)
            {
                MapRoomScannerPlugin.LoggerInstance.LogError($"Scan failed: {e}");
                ErrorMessage.AddMessage("Scan error!");
                break;
            }

            yield return null;
        }

        StopScanFX();

        if (result != PDAScanner.Result.Scan)
        {
            ErrorMessage.AddMessage($"Scan complete: {result}");

            if (result == PDAScanner.Result.Done || result == PDAScanner.Result.Researched)
            {
                if (cachedScannerTool == null)
                    cachedScannerTool = Object.FindObjectOfType<ScannerTool>();

                if (cachedScannerTool?.completeSound != null)
                    Utils.PlayFMODAsset(cachedScannerTool.completeSound, Player.main.transform);
            }
        }

        isScanning = false;
        scanProgress = 0f;
        currentScanName = "";
        scanCoroutine = null;
        lastPercent = -1;
    }

    private static bool TryGetScanTarget(GameObject obj, out PDAScanner.ScanTarget scanTarget)
    {
        scanTarget = new PDAScanner.ScanTarget();
        scanTarget.Initialize(obj);

        return scanTarget.isValid &&
               scanTarget.techType != TechType.None;
    }

    private static bool IsAlreadyFullyScanned(PDAScanner.ScanTarget target)
    {
        return PDAScanner.ContainsCompleteEntry(target.techType);
    }

    private static GameObject GetCurrentScanTarget(GameObject hitObject)
    {
        if (hitObject == null)
            return null;

        if (TryGetScanTarget(hitObject, out PDAScanner.ScanTarget target) &&
            PDAScanner.CanScan(target) == PDAScanner.Result.Scan)
        {
            return hitObject;
        }

        return null;
    }

    private static bool IsWaitingForCamera()
    {
        if (connecting == null)
        {
            connecting = GameObject.Find(
                "uGUI(Clone)/ScreenCanvas/HUD/Content/CameraScannerRoom/Connecting"
            );
        }

        return connecting != null && connecting.activeInHierarchy;
    }

    private static void InitializeScanMaterials()
    {
        Shader shader = ShaderManager.preloadedShaders?.scannerToolScanning;
        if (shader == null)
        {
            MapRoomScannerPlugin.LoggerInstance.LogError("Scanner shader missing!");
            return;
        }

        scanMaterialCircuitFX = new Material(shader);
        scanMaterialCircuitFX.hideFlags = HideFlags.HideAndDontSave;
        scanMaterialCircuitFX.SetColor(ShaderPropertyID._Color, new Color(0.16f, 0.88f, 1f, 1f));

        scanMaterialOrganicFX = new Material(shader);
        scanMaterialOrganicFX.hideFlags = HideFlags.HideAndDontSave;
        scanMaterialOrganicFX.SetColor(ShaderPropertyID._Color, new Color(0f, 1f, 0.33f, 1f));

        float timeScale = MiscSettings.flashes ? 1f : 0.1f;
        scanMaterialCircuitFX.SetFloat(ShaderPropertyID._TimeScale, timeScale);
        scanMaterialOrganicFX.SetFloat(ShaderPropertyID._TimeScale, timeScale);
    }

    private static void PlayScanFX()
    {
        GameObject target = PDAScanner.scanTarget.gameObject;
        if (target == null || scanMaterialCircuitFX == null)
            return;

        StopScanFX();

        scanFX = target.AddComponent<VFXOverlayMaterial>();

        bool isCreature = target.GetComponent<Creature>() != null;
        Material mat = isCreature ? scanMaterialOrganicFX : scanMaterialCircuitFX;

        scanFX.ApplyOverlay(mat, "MapRoomScanFX", false);
    }

    private static void StopScanFX()
    {
        if (scanFX != null)
        {
            scanFX.RemoveOverlay();
            scanFX = null;
        }
    }
}