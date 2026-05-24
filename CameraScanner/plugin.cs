/*
 * Copyright (c) 2026 bud3699
 * All rights reserved. 
 * This code is provided for inspection only. 
 * Modification, redistribution, and AI training are strictly prohibited.
 */

using BepInEx;
using HarmonyLib;
using BepInEx.Logging;

[BepInPlugin("com.bud3699.maproomscanner", "Map Room Scanner", "1.0.0")]
public class MapRoomScannerPlugin : BaseUnityPlugin
{
    public static ManualLogSource LoggerInstance;

    private void Awake()
    {
        LoggerInstance = Logger;
        var harmony = new Harmony("com.bud3699.maproomscanner");
        harmony.PatchAll();
        Logger.LogInfo("Map Room Scanner Patch Applied!");
    }
}