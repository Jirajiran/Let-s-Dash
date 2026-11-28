using UnityEngine;
using LetsDash.Core;
using LetsDash.Entities;
using LetsDash.Combat;
using LetsDash.Audio;

namespace LetsDash.Items
{
    [RequireComponent(typeof(Collider2D))]
    public class PowerUpCrate : MonoBehaviour
    {
        [SerializeField] private Color crateTintColor = new Color(0.96f, 0.72f, 0.15f, 1f);

        private WeaponUpgradeFlags upgradeFlag = WeaponUpgradeFlags.SpreadPlusOne;
        private bool collected;

        private void Awake()
        {
            Collider2D col = GetComponent<Collider2D>();
            if (col != null)
            {
                col.isTrigger = true;
            }

            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb == null)
            {
                rb = gameObject.AddComponent<Rigidbody2D>();
            }
            rb.bodyType = RigidbodyType2D.Kinematic;
            rb.gravityScale = 0f;
            rb.constraints = RigidbodyConstraints2D.FreezeRotation;

            int bodyPlayerLayer = LayerMask.NameToLayer("BodyPlayer");
            if (bodyPlayerLayer >= 0)
            {
                Physics2D.IgnoreLayerCollision(bodyPlayerLayer, gameObject.layer, false);
            }

            SpriteRenderer sr = GetComponentInChildren<SpriteRenderer>();
            if (sr != null)
            {
                crateTintColor = sr.color;
            }
        }

        public void Initialize(WeaponUpgradeFlags flag, Sprite overrideSprite = null)
        {
            upgradeFlag = flag != WeaponUpgradeFlags.None ? flag : WeaponUpgradeFlags.SpreadPlusOne;
            collected = false;

            SpriteRenderer sr = GetComponentInChildren<SpriteRenderer>();
            if (sr != null)
            {
                if (overrideSprite != null)
                {
                    sr.sprite = overrideSprite;
                }
                crateTintColor = sr.color;
            }
        }

        private void OnTriggerEnter2D(Collider2D other)
        {
            if (other != null)
            {
                TryCollect(other.gameObject);
            }
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (collision != null)
            {
                TryCollect(collision.gameObject);
            }
        }

        private void TryCollect(GameObject otherObj)
        {
            if (collected || otherObj == null) return;

            PlayerController collector = otherObj.GetComponentInParent<PlayerController>();
            if (collector == null)
            {
                HitboxRelay relay = otherObj.GetComponentInParent<HitboxRelay>();
                if (relay != null)
                {
                    collector = relay.GetComponentInParent<PlayerController>();
                }
            }

            if (collector == null) return;

            collected = true;

            // Theme "Parallel": Picking up a crate upgrades the OTHER player
            collector.CollectCrateAndUpgradePartner(upgradeFlag);
            GameManager.Instance?.RecordCrateShared(collector.EntityID);

            if (AudioAndVFXManager.Instance != null)
            {
                if (collector.PartnerPlayer != null)
                {
                    AudioAndVFXManager.Instance.PlayPowerTransferVFX(
                        collector.transform.position,
                        collector.PartnerPlayer.transform,
                        crateTintColor
                    );
                }
                else
                {
                    AudioAndVFXManager.Instance.PlayVFX(VFXType.Pickup, collector.transform.position);
                }
            }

            Destroy(gameObject);
        }
    }
}
