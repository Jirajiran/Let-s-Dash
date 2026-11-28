using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LetsDash.Audio
{
    public enum VFXType
    {
        Impact,
        Explosion,
        Pickup,
        Revive,
        DualDeath
    }

    public class AudioAndVFXManager : MonoBehaviour
    {
        public static AudioAndVFXManager Instance { get; private set; }

        [Header("Audio Sources & Clips")]
        [SerializeField] private AudioSource bgmSource;
        [SerializeField] private AudioSource sfxSource;
        [SerializeField] private AudioClip bgmClip;
        [SerializeField] private AudioClip playerFireClip;
        [SerializeField] private AudioClip bossFireClip;
        [SerializeField] private AudioClip hitClip;
        [SerializeField] private AudioClip pickupClip;

        [Header("Pooled VFX Prefabs (5 Slots)")]
        [SerializeField] private GameObject impactVfxPrefab;     // 1. Impact VFX
        [SerializeField] private GameObject explosionVfxPrefab;  // 2. Player/Boss Explosion VFX
        [SerializeField] private GameObject pickupVfxPrefab;     // 3. Pickup VFX
        [SerializeField] private GameObject reviveVfxPrefab;     // 4. Extra Life Revive VFX
        [SerializeField] private GameObject dualDeathVfxPrefab;  // 5. Dual Player Death VFX
        [SerializeField] private int vfxPoolSizePerType = 16;

        [Header("Power Transfer Orb VFX")]
        [SerializeField] private int transferOrbPoolSize = 6;
        [SerializeField] private float transferOrbScale = 0.28f;
        [SerializeField] private float transferTrailTime = 0.22f;
        [SerializeField] private float transferArcHeight = 1.1f;

        private readonly Dictionary<GameObject, List<GameObject>> vfxPools = new Dictionary<GameObject, List<GameObject>>();
        private readonly List<GameObject> transferOrbPool = new List<GameObject>();

        private Sprite transferOrbSprite;
        private Material transferOrbMaterial;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (transferOrbSprite != null)
            {
                if (transferOrbSprite.texture != null)
                {
                    Destroy(transferOrbSprite.texture);
                }
                Destroy(transferOrbSprite);
            }

            if (transferOrbMaterial != null)
            {
                Destroy(transferOrbMaterial);
            }
        }

        public void PrewarmVFXPools()
        {
            PrewarmPrefab(impactVfxPrefab);
            PrewarmPrefab(explosionVfxPrefab);
            PrewarmPrefab(pickupVfxPrefab);
            PrewarmPrefab(reviveVfxPrefab);
            PrewarmPrefab(dualDeathVfxPrefab);
            PrewarmTransferOrbs();
        }

        private void PrewarmPrefab(GameObject prefab)
        {
            if (prefab == null || vfxPools.ContainsKey(prefab)) return;

            var list = new List<GameObject>(vfxPoolSizePerType);
            for (int i = 0; i < vfxPoolSizePerType; i++)
            {
                GameObject instance = Instantiate(prefab, transform);
                instance.SetActive(false);
                list.Add(instance);
            }
            vfxPools[prefab] = list;
        }

        private void PrewarmTransferOrbs()
        {
            EnsureTransferOrbAssets();
            while (transferOrbPool.Count < Mathf.Max(1, transferOrbPoolSize))
            {
                CreateTransferOrbEntry();
            }
        }

        private void EnsureTransferOrbAssets()
        {
            if (transferOrbSprite == null)
            {
                const int size = 32;
                Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;

                float center = (size - 1) * 0.5f;
                float radius = size * 0.48f;
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dist = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                        float alpha = dist >= radius ? 0f : Mathf.Pow(1f - (dist / radius), 1.6f);
                        tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
                    }
                }
                tex.Apply();
                transferOrbSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), size);
            }

            if (transferOrbMaterial == null)
            {
                Shader urpSpriteShader = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
                if (urpSpriteShader == null)
                {
                    urpSpriteShader = Shader.Find("Sprites/Default");
                }
                if (urpSpriteShader != null)
                {
                    transferOrbMaterial = new Material(urpSpriteShader);
                }
            }
        }

        private GameObject CreateTransferOrbEntry()
        {
            EnsureTransferOrbAssets();

            GameObject orb = new GameObject("PowerTransferOrb");
            orb.transform.SetParent(transform, false);
            orb.transform.localScale = Vector3.one * transferOrbScale;

            SpriteRenderer sr = orb.AddComponent<SpriteRenderer>();
            sr.sprite = transferOrbSprite;
            sr.sortingOrder = 15;
            if (transferOrbMaterial != null)
            {
                sr.sharedMaterial = transferOrbMaterial;
            }

            TrailRenderer trail = orb.AddComponent<TrailRenderer>();
            trail.time = transferTrailTime;
            trail.startWidth = transferOrbScale * 0.75f;
            trail.endWidth = 0f;
            trail.minVertexDistance = 0.04f;
            trail.numCapVertices = 4;
            trail.sortingOrder = 14;
            if (transferOrbMaterial != null)
            {
                trail.sharedMaterial = transferOrbMaterial;
            }

            orb.SetActive(false);
            transferOrbPool.Add(orb);
            return orb;
        }

        public void PlayBGM()
        {
            if (bgmSource != null && bgmClip != null)
            {
                bgmSource.clip = bgmClip;
                bgmSource.loop = true;
                if (!bgmSource.isPlaying)
                {
                    bgmSource.Play();
                }
            }
        }

        public void StopBGM()
        {
            if (bgmSource != null && bgmSource.isPlaying)
            {
                bgmSource.Stop();
            }
        }

        public void PlayPlayerFireSFX() => PlayOneShot(playerFireClip, 0.25f);
        public void PlayBossFireSFX() => PlayOneShot(bossFireClip, 0.35f);
        public void PlayHitSFX() => PlayOneShot(hitClip, 0.7f);
        public void PlayPickupSFX() => PlayOneShot(pickupClip, 0.8f);

        private void PlayOneShot(AudioClip clip, float volume)
        {
            if (sfxSource != null && clip != null)
            {
                sfxSource.PlayOneShot(clip, volume);
            }
        }

        public void SpawnImpactVFX(Vector2 pos) => SpawnVFX(impactVfxPrefab, pos, 0.35f);
        public void SpawnExplosionVFX(Vector2 pos) => SpawnVFX(explosionVfxPrefab, pos, 0.9f);
        public void SpawnPickupVFX(Vector2 pos) => SpawnVFX(pickupVfxPrefab, pos, 0.55f);
        public void SpawnReviveVFX(Vector2 pos) => SpawnVFX(reviveVfxPrefab, pos, 0.85f);
        public void SpawnDualDeathVFX(Vector2 pos) => SpawnVFX(dualDeathVfxPrefab, pos, 1.0f);

        public void PlayVFX(VFXType vfxType, Vector2 pos)
        {
            switch (vfxType)
            {
                case VFXType.Impact:
                    SpawnImpactVFX(pos);
                    break;
                case VFXType.Explosion:
                    SpawnExplosionVFX(pos);
                    break;
                case VFXType.Pickup:
                    SpawnPickupVFX(pos);
                    break;
                case VFXType.Revive:
                    SpawnReviveVFX(pos);
                    break;
                case VFXType.DualDeath:
                    SpawnDualDeathVFX(pos);
                    break;
            }
        }

        public void PlayPowerTransferVFX(Vector3 startPointA, Transform targetPointB, Color orbColor, float duration = 0.4f)
        {
            if (targetPointB == null)
            {
                PlayVFX(VFXType.Pickup, startPointA);
                return;
            }

            PrewarmTransferOrbs();

            GameObject orb = transferOrbPool.FirstOrDefault(o => o != null && !o.activeSelf);
            if (orb == null)
            {
                orb = CreateTransferOrbEntry();
            }

            SpriteRenderer sr = orb.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                sr.color = orbColor;
            }

            orb.transform.position = startPointA;
            orb.SetActive(true);

            TrailRenderer trail = orb.GetComponent<TrailRenderer>();
            if (trail != null)
            {
                Color tailColor = new Color(orbColor.r, orbColor.g, orbColor.b, 0f);
                trail.startColor = orbColor;
                trail.endColor = tailColor;
                trail.Clear();
            }

            StartCoroutine(AnimateTransferOrbCoroutine(orb, trail, startPointA, targetPointB, Mathf.Max(0.05f, duration)));
        }

        private IEnumerator AnimateTransferOrbCoroutine(
            GameObject orb,
            TrailRenderer trail,
            Vector3 startPointA,
            Transform targetPointB,
            float duration)
        {
            Vector3 endPos = targetPointB != null ? targetPointB.position : startPointA;
            Vector3 initialDelta = endPos - startPointA;
            Vector3 arcNormal = initialDelta.sqrMagnitude > 0.0001f
                ? new Vector3(-initialDelta.y, initialDelta.x, 0f).normalized
                : Vector3.up;

            // Keep the subtle Bezier arc arcing consistently upward when players are horizontally separated
            if (arcNormal.y < 0f)
            {
                arcNormal = -arcNormal;
            }

            float elapsed = 0f;
            while (elapsed < duration)
            {
                if (targetPointB == null || !targetPointB.gameObject.activeInHierarchy)
                {
                    break;
                }

                endPos = targetPointB.position;
                float t = Mathf.Clamp01(elapsed / duration);
                float eased = t * t * (3f - 2f * t);
                float u = 1f - eased;

                float dist = Vector3.Distance(startPointA, endPos);
                float dynamicArc = Mathf.Min(transferArcHeight, dist * 0.35f + 0.25f);
                Vector3 controlPoint = (startPointA + endPos) * 0.5f + arcNormal * dynamicArc;

                if (orb != null)
                {
                    orb.transform.position = (u * u) * startPointA + (2f * u * eased) * controlPoint + (eased * eased) * endPos;
                }

                elapsed += Time.deltaTime;
                yield return null;
            }

            if (targetPointB != null && targetPointB.gameObject.activeInHierarchy)
            {
                endPos = targetPointB.position;
            }

            PlayVFX(VFXType.Pickup, endPos);

            if (trail != null)
            {
                trail.Clear();
            }
            if (orb != null)
            {
                orb.transform.position = endPos;
                orb.SetActive(false);
            }
        }

        private void SpawnVFX(GameObject prefab, Vector2 pos, float duration)
        {
            if (prefab == null) return;
            if (!vfxPools.TryGetValue(prefab, out var pool))
            {
                PrewarmPrefab(prefab);
                pool = vfxPools[prefab];
            }

            GameObject vfx = pool.FirstOrDefault(v => !v.activeSelf);
            if (vfx == null)
            {
                vfx = Instantiate(prefab, transform);
                pool.Add(vfx);
            }

            vfx.transform.position = pos;
            vfx.SetActive(true);
            StartCoroutine(ReturnVFXAfterDelay(vfx, duration));
        }

        private static IEnumerator ReturnVFXAfterDelay(GameObject vfx, float delay)
        {
            yield return new WaitForSecondsRealtime(delay);
            if (vfx != null)
            {
                vfx.SetActive(false);
            }
        }
    }
}
