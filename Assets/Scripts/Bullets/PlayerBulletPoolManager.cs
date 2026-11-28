using System;
using System.Collections.Generic;
using UnityEngine;
using LetsDash.Core;
using LetsDash.Combat;
using LetsDash.Audio;
using LetsDash.Entities;
using LetsDash.Items;

namespace LetsDash.Bullets
{
    public class PlayerBulletPoolManager : MonoBehaviour
    {
        public static PlayerBulletPoolManager Instance { get; private set; }

        private const int RingLookaheadWindow = 8;
        private const int CastBufferSize = 8;

        [Header("Standalone Player Bullet Pools")]
        [SerializeField, Range(50, 1500)] private int poolSizePerPlayer = 300;
        [SerializeField] private GameObject player0BulletPrefab; // Left Player (ID 0)
        [SerializeField] private GameObject player1BulletPrefab; // Right Player (ID 1)
        [SerializeField] private LayerMask wallBlockingMask;
        [SerializeField, Min(0.02f)] private float defaultHitRadius = 0.12f;
        [SerializeField] private Transform poolContainer;

        private class PlayerBulletSlot
        {
            public bool isActive;
            public GameObject visualObj;
            public SpriteRenderer spriteRenderer;
            public Transform transformRef;
            public GameObject sourcePrefab;
            public int playerID;
            public Vector2 prevPos;
            public Vector2 velocity;
            public float age;
            public float maxLifeTime;
            public float damage;
            public float baseHitRadius;
            public float hitRadius;
            public Vector3 baseLocalScale;
            public LayerMask bossLayerMask;
        }

        private class PlayerPool
        {
            public readonly List<PlayerBulletSlot> slots = new List<PlayerBulletSlot>(300);
            public int ringCursor;
            public int activeCount;
            public bool initialized;
        }

        private struct PrefabVisualInfo
        {
            public float hitRadius;
            public Vector3 localScale;
        }

        private readonly PlayerPool[] pools = { new PlayerPool(), new PlayerPool() };
        private readonly Dictionary<GameObject, PrefabVisualInfo> prefabInfoCache = new Dictionary<GameObject, PrefabVisualInfo>(4);
        private readonly RaycastHit2D[] castHitsBuffer = new RaycastHit2D[CastBufferSize];

        private GameObject fallbackTemplatePlayer0;
        private GameObject fallbackTemplatePlayer1;
        private Sprite fallbackCircleSprite;
        private Material fallbackSpriteMaterial;

        public int ActiveBulletCount => pools[0].activeCount + pools[1].activeCount;

        public static PlayerBulletPoolManager GetOrCreateInstance()
        {
            if (Instance != null) return Instance;

            PlayerBulletPoolManager existing = FindFirstObjectByType<PlayerBulletPoolManager>();
            if (existing != null)
            {
                Instance = existing;
                return Instance;
            }

            GameObject go = new GameObject("@PlayerBulletPoolManager");
            Instance = go.AddComponent<PlayerBulletPoolManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            Physics2D.queriesHitTriggers = true;

            if (poolContainer == null)
            {
                poolContainer = transform;
            }

            if (wallBlockingMask.value == 0)
            {
                int wallsLayer = LayerMask.NameToLayer("Walls");
                if (wallsLayer >= 0)
                {
                    wallBlockingMask = 1 << wallsLayer;
                }
            }
        }

        private void OnEnable()
        {
            GameManager.OnGameStateChanged += HandleGameStateChanged;
        }

        private void OnDisable()
        {
            GameManager.OnGameStateChanged -= HandleGameStateChanged;
        }

        private void OnValidate()
        {
            poolSizePerPlayer = Mathf.Clamp(poolSizePerPlayer, 50, 1500);
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            if (fallbackCircleSprite != null)
            {
                if (fallbackCircleSprite.texture != null)
                {
                    Destroy(fallbackCircleSprite.texture);
                }
                Destroy(fallbackCircleSprite);
            }

            if (fallbackSpriteMaterial != null)
            {
                Destroy(fallbackSpriteMaterial);
            }
        }

        private void HandleGameStateChanged(GameState newState)
        {
            if (newState == GameState.Menu || newState == GameState.Countdown || newState == GameState.GameOver || newState == GameState.Victory)
            {
                DeactivateAllBullets();
            }
        }

        public void SpawnPlayerBullet(
            int playerID,
            Vector2 origin,
            float angleDeg,
            float speed,
            float maxLifeTime,
            float damage,
            LayerMask bossLayerMask,
            float scaleMultiplier = 1f)
        {
            int normalizedID = playerID == 1 ? 1 : 0;
            GameObject targetPrefab = normalizedID == 0 ? player0BulletPrefab : player1BulletPrefab;
            if (targetPrefab == null)
            {
                targetPrefab = GetOrCreateFallbackTemplate(normalizedID);
            }

            PlayerPool pool = pools[normalizedID];
            if (!pool.initialized)
            {
                InitializePlayerPool(normalizedID, pool, targetPrefab);
            }

            PlayerBulletSlot slot = AcquireSlotO1(pool, out bool wasAlreadyActive);
            if (slot == null) return;

            if (slot.sourcePrefab != targetPrefab || slot.visualObj == null)
            {
                RebuildSlotVisual(slot, targetPrefab);
            }

            if (slot.visualObj == null) return;

            if (bossLayerMask.value == 0)
            {
                int bossLayer = LayerMask.NameToLayer("Boss");
                bossLayerMask = bossLayer >= 0
                    ? (1 << bossLayer)
                    : ~LayerMask.GetMask("BodyPlayer", "Ignore Raycast", "UI");
            }

            float rad = angleDeg * Mathf.Deg2Rad;
            Vector2 dir = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad));
            float clampedScale = Mathf.Max(0.25f, scaleMultiplier);

            slot.isActive = true;
            slot.playerID = normalizedID;
            slot.prevPos = origin;
            slot.velocity = dir * speed;
            slot.age = 0f;
            slot.maxLifeTime = Mathf.Max(0.05f, maxLifeTime);
            slot.damage = damage;
            slot.hitRadius = slot.baseHitRadius * clampedScale;
            slot.bossLayerMask = bossLayerMask;

            if (!wasAlreadyActive)
            {
                pool.activeCount++;
            }

            slot.transformRef.localScale = slot.baseLocalScale * clampedScale;
            slot.transformRef.position = origin;
            slot.transformRef.rotation = Quaternion.Euler(0f, 0f, angleDeg);

            if (!slot.visualObj.activeSelf)
            {
                slot.visualObj.SetActive(true);
            }
        }

        private void InitializePlayerPool(int playerIndex, PlayerPool pool, GameObject initialPrefab)
        {
            if (poolContainer == null)
            {
                poolContainer = transform;
            }

            int capacity = Mathf.Clamp(poolSizePerPlayer, 50, 1500);
            pool.slots.Capacity = Mathf.Max(pool.slots.Capacity, capacity);

            for (int i = pool.slots.Count; i < capacity; i++)
            {
                PlayerBulletSlot slot = new PlayerBulletSlot();
                RebuildSlotVisual(slot, initialPrefab);
                pool.slots.Add(slot);
            }

            pool.ringCursor = 0;
            pool.activeCount = 0;
            pool.initialized = true;
        }

        private void RebuildSlotVisual(PlayerBulletSlot slot, GameObject prefab)
        {
            if (slot.visualObj != null)
            {
                Destroy(slot.visualObj);
            }

            if (poolContainer == null)
            {
                poolContainer = transform;
            }

            GameObject obj = Instantiate(prefab, poolContainer);
            obj.SetActive(false);

            PrefabVisualInfo info = GetPrefabVisualInfo(prefab);
            obj.transform.localScale = info.localScale;

            SpriteRenderer sr = obj.GetComponentInChildren<SpriteRenderer>(true);
            if (sr == null)
            {
                EnsureFallbackAssets();
                sr = obj.AddComponent<SpriteRenderer>();
                sr.sprite = fallbackCircleSprite;
                sr.color = Color.white;
                if (fallbackSpriteMaterial != null)
                {
                    sr.sharedMaterial = fallbackSpriteMaterial;
                }
            }

            slot.visualObj = obj;
            slot.spriteRenderer = sr;
            slot.transformRef = obj.transform;
            slot.sourcePrefab = prefab;
            slot.baseHitRadius = info.hitRadius;
            slot.hitRadius = info.hitRadius;
            slot.baseLocalScale = info.localScale;
        }

        private PrefabVisualInfo GetPrefabVisualInfo(GameObject prefab)
        {
            if (prefab != null && prefabInfoCache.TryGetValue(prefab, out PrefabVisualInfo cached))
            {
                return cached;
            }

            Vector3 scale = prefab != null ? prefab.transform.localScale : Vector3.one * 0.24f;
            float computedRadius = defaultHitRadius;

            if (prefab != null)
            {
                float maxAxisScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y));
                CircleCollider2D circle = prefab.GetComponentInChildren<CircleCollider2D>(true);
                if (circle != null)
                {
                    computedRadius = Mathf.Max(0.03f, circle.radius * maxAxisScale);
                }
                else
                {
                    BoxCollider2D box = prefab.GetComponentInChildren<BoxCollider2D>(true);
                    if (box != null)
                    {
                        computedRadius = Mathf.Max(0.03f, Mathf.Max(box.size.x * Mathf.Abs(scale.x), box.size.y * Mathf.Abs(scale.y)) * 0.5f);
                    }
                }
            }

            PrefabVisualInfo info = new PrefabVisualInfo
            {
                hitRadius = computedRadius,
                localScale = scale
            };

            if (prefab != null)
            {
                prefabInfoCache[prefab] = info;
            }
            return info;
        }

        private GameObject GetOrCreateFallbackTemplate(int playerIndex)
        {
            EnsureFallbackAssets();

            if (playerIndex == 0)
            {
                if (fallbackTemplatePlayer0 == null)
                {
                    fallbackTemplatePlayer0 = CreateFallbackTemplateObject(
                        "FallbackPlayer0BulletPrefab",
                        new Color(0.38f, 0.72f, 1.0f, 1f)
                    );
                }
                return fallbackTemplatePlayer0;
            }

            if (fallbackTemplatePlayer1 == null)
            {
                fallbackTemplatePlayer1 = CreateFallbackTemplateObject(
                    "FallbackPlayer1BulletPrefab",
                    new Color(1.0f, 0.48f, 0.78f, 1f)
                );
            }
            return fallbackTemplatePlayer1;
        }

        private GameObject CreateFallbackTemplateObject(string objectName, Color tint)
        {
            if (poolContainer == null)
            {
                poolContainer = transform;
            }

            GameObject template = new GameObject(objectName);
            template.SetActive(false);
            template.transform.SetParent(poolContainer, false);
            template.transform.localScale = Vector3.one * 0.24f;

            SpriteRenderer sr = template.AddComponent<SpriteRenderer>();
            sr.sprite = fallbackCircleSprite;
            sr.color = tint;
            if (fallbackSpriteMaterial != null)
            {
                sr.sharedMaterial = fallbackSpriteMaterial;
            }

            CircleCollider2D col = template.AddComponent<CircleCollider2D>();
            col.isTrigger = true;
            col.radius = 0.48f;

            return template;
        }

        private void EnsureFallbackAssets()
        {
            if (fallbackCircleSprite == null)
            {
                fallbackCircleSprite = CreateFallbackCircleSprite(32);
            }

            if (fallbackSpriteMaterial == null)
            {
                Shader spriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")
                                   ?? Shader.Find("Sprites/Default");
                if (spriteShader != null)
                {
                    fallbackSpriteMaterial = new Material(spriteShader);
                }
            }
        }

        private static Sprite CreateFallbackCircleSprite(int size)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            float center = (size - 1) * 0.5f;
            float radius = size * 0.46f;
            float feather = 1.25f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dist = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                    float alpha = Mathf.Clamp01((radius - dist) / feather);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                }
            }

            tex.Apply();
            return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
        }

        private static PlayerBulletSlot AcquireSlotO1(PlayerPool pool, out bool wasAlreadyActive)
        {
            int count = pool.slots.Count;
            if (count == 0)
            {
                wasAlreadyActive = false;
                return null;
            }

            if (pool.ringCursor >= count)
            {
                pool.ringCursor = 0;
            }

            int checks = count < RingLookaheadWindow ? count : RingLookaheadWindow;
            int scanIndex = pool.ringCursor;
            for (int i = 0; i < checks; i++)
            {
                PlayerBulletSlot candidate = pool.slots[scanIndex];
                if (!candidate.isActive)
                {
                    pool.ringCursor = (scanIndex + 1) % count;
                    wasAlreadyActive = false;
                    return candidate;
                }

                scanIndex++;
                if (scanIndex >= count) scanIndex = 0;
            }

            PlayerBulletSlot recycled = pool.slots[pool.ringCursor];
            wasAlreadyActive = recycled.isActive;
            pool.ringCursor = (pool.ringCursor + 1) % count;
            return recycled;
        }

        private void Update()
        {
            if (GameManager.Instance != null && GameManager.Instance.CurrentState != GameState.Playing)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            UpdatePlayerPool(pools[0], dt);
            UpdatePlayerPool(pools[1], dt);
        }

        private void UpdatePlayerPool(PlayerPool pool, float dt)
        {
            if (!pool.initialized || pool.activeCount <= 0) return;

            int count = pool.slots.Count;
            for (int i = 0; i < count; i++)
            {
                PlayerBulletSlot bullet = pool.slots[i];
                if (!bullet.isActive) continue;

                bullet.age += dt;
                if (bullet.age >= bullet.maxLifeTime)
                {
                    ReturnToPool(pool, bullet);
                    continue;
                }

                Vector2 nextPos = bullet.prevPos + bullet.velocity * dt;

                // Intercept active Boss bullets via BulletPoolManager helper
                if (BulletPoolManager.Instance != null &&
                    BulletPoolManager.Instance.TryInterceptBossBulletAtSegment(bullet.prevPos, nextPos, bullet.hitRadius, bullet.playerID))
                {
                    ReturnToPool(pool, bullet);
                    continue;
                }

                Vector2 delta = nextPos - bullet.prevPos;
                float distance = delta.magnitude;

                if (distance > 0.0001f)
                {
                    Vector2 dir = delta / distance;
                    int combinedMask = bullet.bossLayerMask | wallBlockingMask;

                    ContactFilter2D castFilter = new ContactFilter2D
                    {
                        useLayerMask = true,
                        layerMask = combinedMask,
                        useTriggers = true
                    };

                    int hitCount = Physics2D.CircleCast(bullet.prevPos, bullet.hitRadius, dir, castFilter, castHitsBuffer, distance);
                    bool returnedToPool = false;

                    for (int h = 0; h < hitCount; h++)
                    {
                        RaycastHit2D hit = castHitsBuffer[h];
                        Collider2D hitCol = hit.collider;
                        if (hitCol == null) continue;

                        HitboxRelay relay = hitCol.GetComponent<HitboxRelay>();
                        if (relay != null)
                        {
                            if (relay.EntityID != bullet.playerID)
                            {
                                relay.ReceiveBulletHit(bullet.damage, hit.point);
                                AudioAndVFXManager.Instance?.SpawnImpactVFX(hit.point);
                                ReturnToPool(pool, bullet);
                                returnedToPool = true;
                                break;
                            }
                            continue;
                        }

                        if (IsGameplayEntityOrCrate(hitCol))
                        {
                            continue;
                        }

                        if (((1 << hitCol.gameObject.layer) & wallBlockingMask) != 0)
                        {
                            ReturnToPool(pool, bullet);
                            returnedToPool = true;
                            break;
                        }
                    }

                    if (returnedToPool) continue;
                }

                bullet.prevPos = nextPos;
                if (bullet.transformRef != null)
                {
                    bullet.transformRef.position = nextPos;
                }
            }
        }

        private static bool IsGameplayEntityOrCrate(Collider2D col)
        {
            return col.GetComponentInParent<HitboxRelay>() != null
                || col.GetComponentInParent<PlayerController>() != null
                || col.GetComponentInParent<BossController>() != null
                || col.GetComponentInParent<PowerUpCrate>() != null;
        }

        private static void ReturnToPool(PlayerPool pool, PlayerBulletSlot bullet)
        {
            if (bullet == null || !bullet.isActive) return;

            bullet.isActive = false;
            pool.activeCount = Mathf.Max(0, pool.activeCount - 1);

            if (bullet.visualObj != null)
            {
                bullet.visualObj.SetActive(false);
            }
        }

        public void DeactivateAllBullets()
        {
            for (int p = 0; p < pools.Length; p++)
            {
                PlayerPool pool = pools[p];
                for (int i = 0; i < pool.slots.Count; i++)
                {
                    if (pool.slots[i].isActive)
                    {
                        ReturnToPool(pool, pool.slots[i]);
                    }
                }
                pool.activeCount = 0;
                pool.ringCursor = 0;
            }
        }
    }
}
