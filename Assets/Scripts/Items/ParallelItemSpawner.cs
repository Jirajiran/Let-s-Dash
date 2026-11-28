using System;
using System.Collections.Generic;
using UnityEngine;
using LetsDash.Core;

namespace LetsDash.Items
{
    [Serializable]
    public struct CrateUpgradeArtConfig
    {
        public WeaponUpgradeFlags upgradeFlag;
        public Sprite sprite;
    }

    public class ParallelItemSpawner : MonoBehaviour
    {
        [Header("Crate Prefab & Spawn Settings")]
        [SerializeField] private GameObject cratePrefab;
        [SerializeField, Min(0.5f)] private float spawnInterval = 15.0f;
        [SerializeField, Min(0.1f)] private float crateFallSpeed = 1.6f;
        [SerializeField] private float crateDespawnY = -6.5f;

        [Header("Extensible Upgrade Art Variants (Optional)")]
        [SerializeField] private CrateUpgradeArtConfig[] upgradeArtConfigs;

        [Header("Spawn Area Colliders")]
        [SerializeField] private Collider2D leftSpawnArea;
        [SerializeField] private Collider2D rightSpawnArea;

        private readonly List<WeaponUpgradeFlags> availableUpgrades = new List<WeaponUpgradeFlags>();
        private readonly List<PowerUpCrate> activeCrates = new List<PowerUpCrate>(16);

        private float spawnTimer;
        private bool spawnOnLeftNext = true;

        private Sprite fallbackCrateSprite;
        private Material fallbackCrateMaterial;

        private void Awake()
        {
            BuildAvailableUpgradesList();
        }

        private void OnDestroy()
        {
            if (fallbackCrateSprite != null)
            {
                if (fallbackCrateSprite.texture != null)
                {
                    Destroy(fallbackCrateSprite.texture);
                }
                Destroy(fallbackCrateSprite);
            }

            if (fallbackCrateMaterial != null)
            {
                Destroy(fallbackCrateMaterial);
            }
        }

        private void BuildAvailableUpgradesList()
        {
            availableUpgrades.Clear();

            // Prefer Inspector-configured upgradeArtConfigs when populated
            if (upgradeArtConfigs != null)
            {
                for (int i = 0; i < upgradeArtConfigs.Length; i++)
                {
                    WeaponUpgradeFlags flag = upgradeArtConfigs[i].upgradeFlag;
                    if (flag != WeaponUpgradeFlags.None && !availableUpgrades.Contains(flag))
                    {
                        availableUpgrades.Add(flag);
                    }
                }
            }

            // Fallback: dynamically discover all valid WeaponUpgradeFlags via Enum.GetValues
            if (availableUpgrades.Count == 0)
            {
                foreach (WeaponUpgradeFlags flag in Enum.GetValues(typeof(WeaponUpgradeFlags)))
                {
                    if (flag != WeaponUpgradeFlags.None)
                    {
                        availableUpgrades.Add(flag);
                    }
                }
            }
        }

        private void Update()
        {
            if (GameManager.Instance != null && GameManager.Instance.CurrentState != GameState.Playing)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            UpdateActiveCrates(dt);

            spawnTimer += dt;
            if (spawnTimer >= spawnInterval)
            {
                spawnTimer = 0f;
                SpawnCrate();
            }
        }

        private void UpdateActiveCrates(float dt)
        {
            for (int i = activeCrates.Count - 1; i >= 0; i--)
            {
                PowerUpCrate crate = activeCrates[i];
                if (crate == null)
                {
                    activeCrates.RemoveAt(i);
                    continue;
                }

                Vector3 pos = crate.transform.position;
                pos.y -= crateFallSpeed * dt;
                crate.transform.position = pos;

                if (pos.y < crateDespawnY)
                {
                    activeCrates.RemoveAt(i);
                    Destroy(crate.gameObject);
                }
            }
        }

        private void SpawnCrate()
        {
            if (GameManager.Instance != null && GameManager.Instance.CurrentState != GameState.Playing)
            {
                return;
            }

            if (availableUpgrades.Count == 0) BuildAvailableUpgradesList();
            if (availableUpgrades.Count == 0) return;

            bool useLeft = spawnOnLeftNext;
            spawnOnLeftNext = !spawnOnLeftNext;

            Vector2 spawnPos = GetSpawnPosition(useLeft);
            GameObject crateObj = cratePrefab != null
                ? Instantiate(cratePrefab, spawnPos, Quaternion.identity, transform)
                : CreateRuntimeFallbackCrate(spawnPos);

            EnsureCratePhysicsComponents(crateObj);

            int upgradeIdx = ModuloLcgRandom.NextMod(availableUpgrades.Count);
            WeaponUpgradeFlags selectedFlag = availableUpgrades[upgradeIdx];
            Sprite artSprite = FindSpriteForUpgrade(selectedFlag);

            PowerUpCrate crate = crateObj.GetComponent<PowerUpCrate>();
            if (crate == null)
            {
                crate = crateObj.AddComponent<PowerUpCrate>();
            }

            crate.Initialize(selectedFlag, artSprite);
            activeCrates.Add(crate);
        }

        private Vector2 GetSpawnPosition(bool leftSide)
        {
            Collider2D targetArea = leftSide ? leftSpawnArea : rightSpawnArea;
            if (targetArea != null)
            {
                Bounds bounds = targetArea.bounds;
                return new Vector2(
                    ModuloLcgRandom.NextRange(bounds.min.x, bounds.max.x),
                    ModuloLcgRandom.NextRange(bounds.min.y, bounds.max.y)
                );
            }

            float minX = leftSide ? -6.5f : 1.0f;
            float maxX = leftSide ? -1.0f : 6.5f;
            return new Vector2(
                ModuloLcgRandom.NextRange(minX, maxX),
                ModuloLcgRandom.NextRange(1.5f, 3.8f)
            );
        }

        private GameObject CreateRuntimeFallbackCrate(Vector2 position)
        {
            EnsureFallbackCrateAssets();

            GameObject go = new GameObject("PowerUpCrate_Fallback");
            go.transform.SetParent(transform, false);
            go.transform.position = position;
            go.transform.localScale = Vector3.one * 0.55f;

            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = fallbackCrateSprite;
            sr.color = new Color(0.96f, 0.72f, 0.15f, 1f);
            sr.sortingOrder = 5;
            if (fallbackCrateMaterial != null)
            {
                sr.sharedMaterial = fallbackCrateMaterial;
            }

            return go;
        }

        private static void EnsureCratePhysicsComponents(GameObject crateObj)
        {
            if (crateObj == null) return;

            Collider2D col = crateObj.GetComponent<Collider2D>();
            if (col == null)
            {
                col = crateObj.AddComponent<BoxCollider2D>();
            }
            col.isTrigger = true;

            Rigidbody2D rb = crateObj.GetComponent<Rigidbody2D>();
            if (rb == null)
            {
                rb = crateObj.AddComponent<Rigidbody2D>();
            }
            rb.bodyType = RigidbodyType2D.Kinematic;
            rb.gravityScale = 0f;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            rb.constraints = RigidbodyConstraints2D.FreezeRotation;

            int bodyPlayerLayer = LayerMask.NameToLayer("BodyPlayer");
            if (bodyPlayerLayer >= 0)
            {
                Physics2D.IgnoreLayerCollision(bodyPlayerLayer, crateObj.layer, false);
            }
        }

        private void EnsureFallbackCrateAssets()
        {
            if (fallbackCrateSprite == null)
            {
                const int size = 32;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.filterMode = FilterMode.Bilinear;
                tex.wrapMode = TextureWrapMode.Clamp;

                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        bool isBorder = x < 2 || x >= size - 2 || y < 2 || y >= size - 2;
                        tex.SetPixel(x, y, isBorder ? new Color(1f, 0.95f, 0.65f, 1f) : Color.white);
                    }
                }
                tex.Apply();
                fallbackCrateSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
            }

            if (fallbackCrateMaterial == null)
            {
                Shader spriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")
                                   ?? Shader.Find("Sprites/Default");
                if (spriteShader != null)
                {
                    fallbackCrateMaterial = new Material(spriteShader);
                }
            }
        }

        private Sprite FindSpriteForUpgrade(WeaponUpgradeFlags flag)
        {
            if (upgradeArtConfigs == null) return null;
            for (int i = 0; i < upgradeArtConfigs.Length; i++)
            {
                if (upgradeArtConfigs[i].upgradeFlag == flag)
                {
                    return upgradeArtConfigs[i].sprite;
                }
            }
            return null;
        }
    }
}
