using System;
using System.Collections.Generic;
using Astek.Gameplay.ArcSystem;
using Astek.Gameplay.ArcSystem.Core;
using UnityEngine;

namespace Astek.Gameplay
{
    [DisallowMultipleComponent]
    public partial class UnityArcHolder : MonoBehaviour
    {
        protected enum ArcSpacingMode
        {
            Null,
            Degrees,
            ArcLength
        }

        [Header("Arc Properties")]
        [SerializeField] protected float radius = 8f;
        [SerializeField] protected float arcAngle = 40f;
        [SerializeField, Range(0f, 360f)] public float maxArcAngle = 50f;
        [SerializeField] protected float angleOffset = 90f;
        [SerializeField] protected ArcSpacingMode spacingMode = ArcSpacingMode.Degrees;
        [SerializeField, Min(0f)] public float spacing = 6f; // degrees or world units, per mode

        [Header("Arc Layout")]
        [SerializeField, Min(1)] protected int initialCapacity = 10;

        protected List<Transform> _cardTransform;
        protected ArcLayout _layout = new(10);

        protected void Awake()
        {
            _cardTransform  = new(initialCapacity);
            _layout = new(initialCapacity);
        }

        public virtual void AddCard(Transform card)
        {
            card.SetParent(transform, false);
            _cardTransform.Add(card);
            Relayout();
        }
        public virtual void RemoveCard(Transform card)
        {
            _cardTransform.Remove(card);
            Relayout();
        }

        public virtual ArcProperties BuildProperties() =>
            spacingMode switch
            {
                ArcSpacingMode.Null => new ArcProperties()
                {
                    PointsOnArc = _cardTransform.Count,
                    ArcAngle    = Mathf.Clamp(arcAngle, 0, maxArcAngle),
                    Radius      = radius,
                    AngleOffset = angleOffset
                }.WithCentre(new Vector2(0f, -radius)),
                ArcSpacingMode.Degrees => ArcProperties.FromSpacing(_cardTransform.Count, radius, spacing, maxArcAngle, angleOffset)
                    .WithCentre(new Vector2(0f, -radius)),
                ArcSpacingMode.ArcLength => ArcProperties.FromArcLength(_cardTransform.Count, radius, spacing, maxArcAngle, angleOffset)
                    .WithCentre(new Vector2(0f, -radius)),
                _ => throw new ArgumentOutOfRangeException()
            };

        protected virtual void Relayout()
        {
            ArcProperties props = BuildProperties();
            _layout.Update(props); // always apply below, even if cached

            for (int i = 0; i < _layout.Count; i++)
            {
                ref readonly ArcPoint pt = ref _layout[i];
                _cardTransform[i].localPosition = pt.Position();
                _cardTransform[i].localRotation = pt.Rotation();
            }
        }
    }
}