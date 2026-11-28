using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using LetsDash.Core;
using LetsDash.Combat;
using LetsDash.Audio;
using LetsDash.Entities;
using LetsDash.Items;

namespace LetsDash.Bullets
{
    [Serializable]
    public struct BulletPrefabConfig
    {
        public BulletVisualType visualType;
        public GameObject prefab; // Supports CircleCollider2D or BoxCollider2D (isTrigger = true)
        public int initialPoolSize;
        public float hitRadius;
        public float scale;
    }

    public class BulletPoolManager : MonoBehaviour
    {
        public static BulletPoolManager Instance { get; private set; }

        private const int RingLookaheadWindow = 8;
        private const int CastBufferSize = 8;

        [Header("Boss Bullet Pool Configuration (Bullet_1 .. Bullet_3)")]
        [SerializeField, Range(250, 4000)] private int poolSize = 1500;
        [SerializeField] private BulletPrefabConfig[] bulletConfigs;
        [SerializeField] private LayerMask wallBlockingMask;
        [SerializeField] private Transform poolContainer;

        private struct VisualTypeDefaults
        {
            public bool isValid;
            public GameObject prefab;
            public Sprite defaultSprite;
            public Color defaultColor;
            public Material defaultMaterial;
            public float hitRadius;
            public Vector3 defaultScale;
        }

        private readonly List<BulletData> bulletPool = new List<BulletData>(1500);
        private readonly Dictionary<BulletData, SpriteRenderer> bulletSpriteRenderers = new Dictionary<BulletData, SpriteRenderer>(1500);
        private readonly Dictionary<BulletVisualType, VisualTypeDefaults> visualDefaults = new Dictionary<BulletVisualType, VisualTypeDefaults>(3);
        private readonly RaycastHit2D[] castHitsBuffer = new RaycastHit2D[CastBufferSize];

        private GameObject baseTemplatePrefab;
        private GameObject runtimeFallbackTemplate;
        private Sprite runtimeFallbackSprite;
        private Material runtimeFallbackMaterial;
        private VisualTypeDefaults runtimeFallbackDefaults;
        private int ringCursor;
        private int activeBulletCount;
        private bool isPrewarmed;

        public int PoolSize => poolSize;
        public int ActiveBulletCount => activeBulletCount;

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

            CacheVisualDefaults();
        }

        private void OnValidate()
        {
            poolSize = Mathf.Clamp(poolSize, 250, 4000);
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }

            if (runtimeFallbackSprite != null)
            {
                if (runtimeFallbackSprite.texture != null)
                {
                    Destroy(runtimeFallbackSprite.texture);
                }
                Destroy(runtimeFallbackSprite);
            }

            if (runtimeFallbackMaterial != null)
            {
                Destroy(runtimeFallbackMaterial);
            }
        }

        private void CacheVisualDefaults()
        {
            visualDefaults.Clear();
            baseTemplatePrefab = null;

            if (bulletConfigs != null)
            {
                for (int i = 0; i < bulletConfigs.Length; i++)
                {
                    BulletPrefabConfig cfg = bulletConfigs[i];
                    if (cfg.prefab == null) continue;

                    if (baseTemplatePrefab == null)
                    {
                        baseTemplatePrefab = cfg.prefab;
                    }

                    SpriteRenderer sr = cfg.prefab.GetComponentInChildren<SpriteRenderer>(true);
                    float configScale = cfg.scale > 0f ? cfg.scale : 1f;
                    visualDefaults[cfg.visualType] = new VisualTypeDefaults
                    {
                        isValid = true,
                        prefab = cfg.prefab,
                        defaultSprite = sr != null ? sr.sprite : null,
                        defaultColor = sr != null ? sr.color : Color.white,
                        defaultMaterial = sr != null ? sr.sharedMaterial : null,
                        hitRadius = cfg.hitRadius > 0f ? cfg.hitRadius : 0.12f,
                        defaultScale = cfg.prefab.transform.localScale * configScale
                    };
                }
            }
        }

        private void EnsureFallbackTemplateIfNeeded()
        {
            if (baseTemplatePrefab != null) return;

            if (runtimeFallbackTemplate == null)
            {
                if (poolContainer == null)
                {
                    poolContainer = transform;
                }

                if (runtimeFallbackSprite == null)
                {
                    runtimeFallbackSprite = CreateFallbackCircleSprite(32);
                }

                if (runtimeFallbackMaterial == null)
                {
                    Shader spriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default")
                                       ?? Shader.Find("Sprites/Default");
                    if (spriteShader != null)
                    {
                        runtimeFallbackMaterial = new Material(spriteShader);
                    }
                }

                runtimeFallbackTemplate = new GameObject("FallbackBossBulletPrefab");
                runtimeFallbackTemplate.SetActive(false);
                runtimeFallbackTemplate.transform.SetParent(poolContainer, false);
                runtimeFallbackTemplate.transform.localScale = Vector3.one * 0.25f;

                SpriteRenderer sr = runtimeFallbackTemplate.AddComponent<SpriteRenderer>();
                sr.sprite = runtimeFallbackSprite;
                sr.color = Color.white;
                if (runtimeFallbackMaterial != null)
                {
                    sr.sharedMaterial = runtimeFallbackMaterial;
                }

                CircleCollider2D col = runtimeFallbackTemplate.AddComponent<CircleCollider2D>();
                col.isTrigger = true;
                col.radius = 0.45f;

                runtimeFallbackDefaults = new VisualTypeDefaults
                {
                    isValid = true,
                    prefab = runtimeFallbackTemplate,
                    defaultSprite = runtimeFallbackSprite,
                    defaultColor = Color.white,
                    defaultMaterial = runtimeFallbackMaterial,
                    hitRadius = 0.12f,
                    defaultScale = runtimeFallbackTemplate.transform.localScale
                };
            }

            baseTemplatePrefab = runtimeFallbackTemplate;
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

        public IEnumerator PrewarmPoolCoroutine(Action<float> onProgress = null)
        {
            if (isPrewarmed)
            {
                onProgress?.Invoke(1f);
                yield break;
            }

            CacheVisualDefaults();
            EnsureFallbackTemplateIfNeeded();

            int targetCount = Mathf.Clamp(poolSize, 250, 4000);
            bulletPool.Capacity = Mathf.Max(bulletPool.Capacity, targetCount);

            for (int i = bulletPool.Count; i < targetCount; i++)
            {
                CreatePoolEntry(baseTemplatePrefab, BulletVisualType.Bullet_1);

                if ((i + 1) % 40 == 0)
                {
                    onProgress?.Invoke((float)(i + 1) / targetCount);
                    yield return null;
                }
            }

            ringCursor = 0;
            activeBulletCount = 0;
            isPrewarmed = true;
            onProgress?.Invoke(1f);
        }

        private void EnsurePoolReadyIfSkippedPrewarm()
        {
            if (bulletPool.Count > 0) return;

            CacheVisualDefaults();
            EnsureFallbackTemplateIfNeeded();

            int targetCount = Mathf.Clamp(poolSize, 250, 4000);
            bulletPool.Capacity = Mathf.Max(bulletPool.Capacity, targetCount);

            for (int i = 0; i < targetCount; i++)
            {
                CreatePoolEntry(baseTemplatePrefab, BulletVisualType.Bullet_1);
            }

            ringCursor = 0;
            activeBulletCount = 0;
            isPrewarmed = true;
        }

        private BulletData CreatePoolEntry(GameObject templatePrefab, BulletVisualType defaultType)
        {
            GameObject obj = Instantiate(templatePrefab, poolContainer);
            obj.SetActive(false);

            VisualTypeDefaults defaults = GetVisualDefaults(defaultType);
            obj.transform.localScale = defaults.isValid ? defaults.defaultScale : Vector3.one;

            var data = new BulletData
            {
                isActive = false,
                visualObj = obj,
                visualType = defaultType,
                hitRadius = defaults.isValid ? defaults.hitRadius : 0.12f
            };

            SpriteRenderer sr = obj.GetComponentInChildren<SpriteRenderer>(true);
            if (sr == null)
            {
                sr = obj.AddComponent<SpriteRenderer>();
                if (defaults.defaultSprite != null) sr.sprite = defaults.defaultSprite;
                if (defaults.defaultMaterial != null) sr.sharedMaterial = defaults.defaultMaterial;
                sr.color = defaults.defaultColor;
            }
            bulletSpriteRenderers[data] = sr;

            bulletPool.Add(data);
            return data;
        }

        private VisualTypeDefaults GetVisualDefaults(BulletVisualType visualType)
        {
            if (visualDefaults.Count == 0)
            {
                CacheVisualDefaults();
            }

            if (visualDefaults.TryGetValue(visualType, out VisualTypeDefaults defaults) && defaults.isValid)
            {
                return defaults;
            }

            if (visualDefaults.TryGetValue(BulletVisualType.Bullet_1, out VisualTypeDefaults fallback) && fallback.isValid)
            {
                return fallback;
            }

            if (runtimeFallbackDefaults.isValid)
            {
                return runtimeFallbackDefaults;
            }

            return new VisualTypeDefaults
            {
                isValid = false,
                defaultSprite = runtimeFallbackSprite,
                defaultColor = Color.white,
                defaultMaterial = runtimeFallbackMaterial,
                hitRadius = 0.12f,
                defaultScale = Vector3.one * 0.25f
            };
        }

        private BulletData AcquireSlotO1(out bool wasAlreadyActive)
        {
            int count = bulletPool.Count;
            if (count == 0)
            {
                wasAlreadyActive = false;
                return null;
            }

            if (ringCursor >= count)
            {
                ringCursor = 0;
            }

            // O(1) bounded lookahead to grab an inactive bullet near ringCursor
            int checks = count < RingLookaheadWindow ? count : RingLookaheadWindow;
            int scanIndex = ringCursor;
            for (int i = 0; i < checks; i++)
            {
                BulletData candidate = bulletPool[scanIndex];
                if (!candidate.isActive)
                {
                    ringCursor = (scanIndex + 1) % count;
                    wasAlreadyActive = false;
                    return candidate;
                }

                scanIndex++;
                if (scanIndex >= count) scanIndex = 0;
            }

            // Full saturation: immediately steal/recycle the oldest bullet at ringCursor in O(1)
            BulletData recycled = bulletPool[ringCursor];
            wasAlreadyActive = recycled.isActive;
            ringCursor = (ringCursor + 1) % count;
            return recycled;
        }

        public BulletData SpawnBossBullet(
            BulletVisualType visualType,
            PathPatternType pattern,
            Vector2 origin,
            float angleA,
            float speed,
            float maxLifeTime,
            float damage,
            LayerMask targetLayerMask,
            int ownerEntityID)
        {
            return SpawnBullet(
                visualType,
                pattern,
                origin,
                angleA,
                speed,
                maxLifeTime,
                damage,
                targetLayerMask,
                ownerEntityID
            );
        }

        public BulletData SpawnBullet(
            BulletVisualType visualType,
            PathPatternType pattern,
            Vector2 origin,
            float angleA,
            float speed,
            float maxLifeTime,
            float damage,
            LayerMask targetLayerMask,
            int ownerEntityID)
        {
            EnsurePoolReadyIfSkippedPrewarm();

            BulletData bullet = AcquireSlotO1(out bool wasAlreadyActive);
            if (bullet == null || bullet.visualObj == null)
            {
                return null;
            }

            VisualTypeDefaults typeDefaults = GetVisualDefaults(visualType);

            bullet.isActive = true;
            bullet.originPos = origin;
            bullet.prevPos = origin;
            bullet.age_t = 0f;
            bullet.maxLifeTime = Mathf.Max(0.05f, maxLifeTime);
            bullet.angle_a = angleA;
            bullet.speed = speed;
            bullet.damage = damage;
            bullet.pattern = pattern;
            bullet.visualType = visualType;
            bullet.hitRadius = typeDefaults.hitRadius;
            bullet.targetLayerMask = targetLayerMask;
            bullet.ownerEntityID = ownerEntityID;

            if (!wasAlreadyActive)
            {
                activeBulletCount++;
            }

            if (bulletSpriteRenderers.TryGetValue(bullet, out SpriteRenderer sr) && sr != null)
            {
                if (typeDefaults.defaultMaterial != null && sr.sharedMaterial != typeDefaults.defaultMaterial)
                {
                    sr.sharedMaterial = typeDefaults.defaultMaterial;
                }
                if (typeDefaults.defaultSprite != null)
                {
                    sr.sprite = typeDefaults.defaultSprite;
                }
                sr.color = typeDefaults.defaultColor;
            }

            Transform tf = bullet.visualObj.transform;
            tf.localScale = typeDefaults.defaultScale;
            tf.position = origin;
            tf.rotation = Quaternion.Euler(0f, 0f, angleA);

            if (!bullet.visualObj.activeSelf)
            {
                bullet.visualObj.SetActive(true);
            }

            return bullet;
        }

        /// <summary>
        /// Allows standalone PlayerBulletPoolManager bullets to intercept and destroy active boss bullets.
        /// </summary>
        public bool TryInterceptBossBulletAtSegment(Vector2 segStart, Vector2 segEnd, float playerBulletRadius, int playerEntityID)
        {
            int poolCount = bulletPool.Count;
            if (poolCount == 0) return false;

            float safePlayerRadius = Mathf.Max(0.01f, playerBulletRadius);
            float segMinY = Mathf.Min(segStart.y, segEnd.y);
            float segMaxY = Mathf.Max(segStart.y, segEnd.y);

            for (int i = 0; i < poolCount; i++)
            {
                BulletData enemy = bulletPool[i];
                if (!enemy.isActive || enemy.ownerEntityID != 2) continue;

                float combinedRadius = safePlayerRadius + enemy.hitRadius;
                // Fast Y-axis bounding rejection before segment distance check
                if (enemy.prevPos.y < segMinY - combinedRadius - 0.1f ||
                    enemy.prevPos.y > segMaxY + combinedRadius + 0.1f)
                {
                    continue;
                }

                if (DistancePointToSegmentSq(enemy.prevPos, segStart, segEnd) <= combinedRadius * combinedRadius)
                {
                    GameManager.Instance?.RecordBulletIntercept(playerEntityID);
                    AudioAndVFXManager.Instance?.SpawnImpactVFX(enemy.prevPos);
                    ReturnToPool(enemy);
                    return true;
                }
            }

            return false;
        }

        private void Update()
        {
            if (GameManager.Instance != null && GameManager.Instance.CurrentState != GameState.Playing)
            {
                return;
            }

            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            int poolCount = bulletPool.Count;
            for (int i = 0; i < poolCount; i++)
            {
                BulletData bullet = bulletPool[i];
                if (!bullet.isActive) continue;

                bullet.age_t += dt;

                if (bullet.age_t >= bullet.maxLifeTime)
                {
                    ReturnToPool(bullet);
                    continue;
                }

                Vector2 localOffset = PathFormulaLibrary.Instance != null
                    ? PathFormulaLibrary.Instance.EvaluatePosition(bullet.pattern, bullet.age_t, bullet.angle_a) * bullet.speed
                    : new Vector2(Mathf.Cos(bullet.angle_a * Mathf.Deg2Rad), Mathf.Sin(bullet.angle_a * Mathf.Deg2Rad)) * (bullet.speed * bullet.age_t);

                Vector2 nextPos = bullet.originPos + localOffset;

                Vector2 delta = nextPos - bullet.prevPos;
                float distance = delta.magnitude;

                if (distance > 0.0001f)
                {
                    Vector2 dir = delta / distance;
                    int combinedMask = bullet.targetLayerMask | wallBlockingMask;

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
                            if (relay.EntityID != bullet.ownerEntityID)
                            {
                                relay.ReceiveBulletHit(bullet.damage, hit.point);
                                AudioAndVFXManager.Instance?.SpawnImpactVFX(hit.point);
                                ReturnToPool(bullet);
                                returnedToPool = true;
                                break;
                            }
                            continue;
                        }

                        // Never destroy bullets via wallBlockingMask if collider belongs to a gameplay entity or crate
                        if (IsGameplayEntityOrCrate(hitCol))
                        {
                            continue;
                        }

                        // Hit Arena Boundary Wall
                        if (((1 << hitCol.gameObject.layer) & wallBlockingMask) != 0)
                        {
                            ReturnToPool(bullet);
                            returnedToPool = true;
                            break;
                        }
                    }

                    if (returnedToPool) continue;
                }

                bullet.prevPos = nextPos;
                bullet.visualObj.transform.position = nextPos;
            }
        }

        private static bool IsGameplayEntityOrCrate(Collider2D col)
        {
            return col.GetComponentInParent<HitboxRelay>() != null
                || col.GetComponentInParent<PlayerController>() != null
                || col.GetComponentInParent<BossController>() != null
                || col.GetComponentInParent<PowerUpCrate>() != null;
        }

        private static float DistancePointToSegmentSq(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-6f) return (p - a).sqrMagnitude;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq);
            Vector2 closest = a + ab * t;
            return (p - closest).sqrMagnitude;
        }

        public void ReturnToPool(BulletData bullet)
        {
            if (bullet == null || !bullet.isActive) return;

            bullet.isActive = false;
            activeBulletCount = Mathf.Max(0, activeBulletCount - 1);

            VisualTypeDefaults typeDefaults = GetVisualDefaults(bullet.visualType);
            if (bulletSpriteRenderers.TryGetValue(bullet, out SpriteRenderer sr) && sr != null)
            {
                if (typeDefaults.defaultSprite != null) sr.sprite = typeDefaults.defaultSprite;
                sr.color = typeDefaults.defaultColor;
            }

            if (bullet.visualObj != null)
            {
                bullet.visualObj.transform.localScale = typeDefaults.defaultScale;
                bullet.visualObj.SetActive(false);
            }
        }

        public void DeactivateAllBullets()
        {
            for (int i = 0; i < bulletPool.Count; i++)
            {
                if (bulletPool[i].isActive)
                {
                    ReturnToPool(bulletPool[i]);
                }
            }

            activeBulletCount = 0;
            ringCursor = 0;
        }
    }
}
