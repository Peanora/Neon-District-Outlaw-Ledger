using UnityEngine;

namespace NeonDistrict.Gameplay.Combat
{
    [DefaultExecutionOrder(110)]
    public sealed class WeaponFeedbackPresenter : MonoBehaviour
    {
        private WeaponCombatController source;
        private Light flash;
        private LineRenderer tracer;
        private readonly LineRenderer[] sparks = new LineRenderer[6];
        private Material glow;
        private float remaining;
        private int shotFrame;

        public void Bind(WeaponCombatController controller)
        {
            Unsubscribe();
            source = controller;
            if (isActiveAndEnabled && source) source.FeedbackPublished += Present;
        }

        private void OnEnable()
        {
            if (source) source.FeedbackPublished += Present;
        }

        private void OnDisable() => Unsubscribe();

        internal void Unbind(WeaponCombatController controller)
        {
            if (source == controller) Bind(null);
        }

        private void Unsubscribe()
        {
            if (source) source.FeedbackPublished -= Present;
            ClearEffects();
        }

        internal void ClearEffects(WeaponCombatController controller)
        {
            if (source == controller && remaining > 0f) ClearEffects();
        }

        private void ClearEffects()
        {
            remaining = 0;
            if (flash) flash.enabled = false;
            if (tracer) tracer.enabled = false;
            foreach (var spark in sparks) if (spark) spark.enabled = false;
        }

        private LineRenderer CreateLine(string label, float width)
        {
            var line = new GameObject(label).AddComponent<LineRenderer>();
            line.transform.SetParent(transform, false);
            line.sharedMaterial = glow;
            line.useWorldSpace = true;
            line.positionCount = 2;
            line.startWidth = width;
            line.endWidth = .002f;
            line.enabled = false;
            return line;
        }

        private void Present(CombatFeedback feedback)
        {
            if (!feedback.Fired) return;
            if (!flash)
            {
                flash = new GameObject("MuzzleFlash").AddComponent<Light>();
                flash.transform.SetParent(transform, false);
                flash.type = LightType.Point;
                flash.range = 2.3f;
                flash.intensity = 5f;
                flash.color = new Color(1, .57f, .18f);
                var shader = Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Sprites/Default");
                if (shader) glow = new Material(shader) { color = new Color(4f, 1.6f, .3f) };
                tracer = CreateLine("BulletTracer", .016f);
                for (int i = 0; i < sparks.Length; i++) sparks[i] = CreateLine("ImpactSpark", .027f);
            }

            remaining = .12f;
            shotFrame = Time.frameCount;
            flash.transform.position = feedback.MuzzlePosition;
            flash.enabled = tracer.enabled = !feedback.IsMelee;
            tracer.SetPosition(0, feedback.MuzzlePosition);
            tracer.SetPosition(1, feedback.HitPoint);
            var normal = feedback.HitNormal;
            if (normal == Vector3.zero) normal = (feedback.MuzzlePosition - feedback.HitPoint).normalized;
            var rotation = normal == Vector3.zero ? Quaternion.identity : Quaternion.FromToRotation(Vector3.forward, normal);
            for (int i = 0; i < sparks.Length; i++)
            {
                var spark = sparks[i];
                spark.enabled = feedback.DidHit;
                if (!spark.enabled) continue;
                float angle = i * Mathf.PI * 2 / sparks.Length;
                var ray = rotation * new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), .65f);
                spark.SetPosition(0, feedback.HitPoint);
                spark.SetPosition(1, feedback.HitPoint + ray * (.13f + .035f * (i % 3)));
            }
        }

        private void LateUpdate()
        {
            if (remaining <= 0) return;
            if (!source || !source.isActiveAndEnabled || !source.OnFoot)
            {
                ClearEffects();
                return;
            }
            if (shotFrame == Time.frameCount) return;
            remaining -= Time.unscaledDeltaTime;
            if (remaining < .065f) flash.enabled = false;
            else if (flash.enabled) flash.transform.position = source.MuzzlePosition;
            if (remaining < .035f) tracer.enabled = false;
            if (remaining <= 0) foreach (var spark in sparks) spark.enabled = false;
        }

        private void OnDestroy()
        {
            if (glow) Destroy(glow);
            if (flash) Destroy(flash.gameObject);
            if (tracer) Destroy(tracer.gameObject);
            foreach (var spark in sparks) if (spark) Destroy(spark.gameObject);
        }
    }
}
