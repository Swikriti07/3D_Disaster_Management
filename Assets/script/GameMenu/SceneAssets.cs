using UnityEngine;

// A part of the textures, models and materials one scene needs. SceneLoader reads these
// one after another, so the progress bar keeps moving. Made by Tools > Rebuild Loading Lists.
public class SceneAssets : ScriptableObject
{
    public int parts;            // how many of these the scene has
    public Object[] assets;
}
