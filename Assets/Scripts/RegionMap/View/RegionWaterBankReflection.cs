using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// Mirrors the banks into a river surface that uses Vastcore/RegionAlpineWater (its _BankReflection* inputs), for any
    /// environment package or scene. Put it on the object that holds the water renderers and call <see cref="Configure"/> where
    /// their meshes are readable (the editor): it keeps up to 1024 water vertices. Each refresh fits the mirror plane to the
    /// water around where the camera looks (one plane for a whole stepped, sloping reach sits too far from the surface, and the
    /// shader fades the mirror out 0.06-0.4 m off the plane), a hidden camera renders the reflected view, and the result reaches
    /// the renderers through a property block, so the shared water material asset is never changed. It refreshes itself every frame
    /// from Camera.main (editor and play); a script that renders its own captures calls <see cref="RefreshAll"/> first.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public sealed class RegionWaterBankReflection : MonoBehaviour
    {
        private static readonly int ReflectionTexture = Shader.PropertyToID("_BankReflectionTex");
        private static readonly int ReflectionMatrix = Shader.PropertyToID("_BankReflectionVP");
        private static readonly int ReflectionPlane = Shader.PropertyToID("_BankReflectionPlane");
        private static readonly int ReflectionStrength = Shader.PropertyToID("_BankReflectionStrength");
        private static readonly List<RegionWaterBankReflection> Enabled = new List<RegionWaterBankReflection>();
        private const int Height = 360;
        private const int MaxPlaneSamples = 1024;
        // The plane is fitted around the water this far ahead of the camera, with a Gaussian weight of this radius.
        private const float FocusAhead = 18f, FocusRadius = 25f;

        [SerializeField, Range(0f, 1f)] private float strength = 1f;
        // Water vertices in this object's space, kept when the package is built (imported water meshes are rarely readable in play).
        [SerializeField] private Vector3[] samples = System.Array.Empty<Vector3>();

        private MeshRenderer[] _water = System.Array.Empty<MeshRenderer>();
        private MaterialPropertyBlock _block;
        private Camera _camera;
        private RenderTexture _target;
        private Vector3 _point, _normal = Vector3.up;
        private bool _hasRenderers, _supported = true;
        private Vector3 _fittedFocus = new Vector3(float.NaN, 0f, 0f);
        private float _lastRenderTime = float.NegativeInfinity;
        private Vector3 _lastPosition;
        private Quaternion _lastRotation;
        private System.Func<float, float> _stageOffset;

        public float Strength => strength;

        /// <summary>Weighted RMS distance (m) of the water around the last focus from the mirror plane (the review reports it).</summary>
        public float PlaneRms { get; private set; }

        public int SampleCount => samples?.Length ?? 0;

        /// <summary>The last reflected view (null until the first refresh); the review saves it as evidence.</summary>
        public RenderTexture Reflection => _target;

        public void SetStageOffset(System.Func<float, float> offset)
        {
            _stageOffset = offset;
            _fittedFocus.x = float.NaN;
            _lastRenderTime = float.NegativeInfinity;
        }

        /// <summary>Sets the strength and keeps the water vertices (call where the meshes are readable, e.g. the editor).</summary>
        public void Configure(float value)
        {
            strength = Mathf.Clamp01(value);
            var kept = new List<Vector3>();
            Matrix4x4 toLocal = transform.worldToLocalMatrix;
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>(true))
            {
                Mesh mesh = filter.sharedMesh;
                if (!mesh || !filter.GetComponent<MeshRenderer>()) continue;
#if UNITY_EDITOR
                // The editor keeps imported meshes on the CPU even when Read/Write is off.
                bool readable = !Application.isPlaying || mesh.isReadable;
#else
                bool readable = mesh.isReadable;
#endif
                if (!readable) continue;
                Matrix4x4 local = toLocal * filter.transform.localToWorldMatrix;
                foreach (Vector3 vertex in mesh.vertices) kept.Add(local.MultiplyPoint3x4(vertex));
            }
            int stride = Mathf.Max(1, Mathf.CeilToInt(kept.Count / (float)MaxPlaneSamples));
            var thinned = new List<Vector3>(MaxPlaneSamples);
            for (int i = 0; i < kept.Count; i += stride) thinned.Add(kept[i]);
            samples = thinned.ToArray();
        }

        /// <summary>Renders every enabled reflection for <paramref name="view"/> now; returns how many are showing.</summary>
        public static int RefreshAll(Camera view, float aspect)
        {
            int shown = 0;
            foreach (RegionWaterBankReflection reflection in Enabled.ToArray())
                if (reflection && reflection.Refresh(view, aspect, true)) shown++;
            return shown;
        }

        private void OnEnable()
        {
            if (!Enabled.Contains(this)) Enabled.Add(this);
            _hasRenderers = false;
            _fittedFocus = new Vector3(float.NaN, 0f, 0f);
        }

        private void OnDisable()
        {
            Enabled.Remove(this);
            Hide();
            ReleaseTarget();
            if (_camera) Release(_camera.gameObject);
            _camera = null;
        }

        private void LateUpdate()
        {
            Camera view = Camera.main;
            if (view && gameObject.scene.IsValid()) Refresh(view, view.aspect, false);
        }

        /// <summary>Renders the mirrored view when the camera moved (or when forced); false when nothing is shown.</summary>
        public bool Refresh(Camera source, float aspect, bool force)
        {
            if (!_supported || strength <= 0f || !source) return false;
            if (!_hasRenderers && !FindWater())
            {
                _supported = false;
                return false;
            }
            Vector3 position = source.transform.position;
            Vector3 ahead = source.transform.forward;
            ahead.y = 0f;
            Vector3 focus = position + (ahead.sqrMagnitude > 1e-4f ? ahead.normalized : Vector3.zero) * FocusAhead;
            if (float.IsNaN(_fittedFocus.x) || (focus - _fittedFocus).sqrMagnitude > 1f) FitPlane(focus);
            // From below the surface (or level with it) there is nothing to mirror.
            if (Vector3.Dot(_normal, position - _point) < .05f)
            {
                Hide();
                return false;
            }
            Quaternion rotation = source.transform.rotation;
            float now = Time.realtimeSinceStartup;
            float elapsed = now - _lastRenderTime;
            int width = Mathf.RoundToInt(Height * Mathf.Clamp(aspect, .8f, 3f));
            if (!force && _target && _target.width == width &&
                (elapsed < .075f || (elapsed < .5f && (_lastPosition - position).sqrMagnitude < .0025f
                    && Quaternion.Angle(_lastRotation, rotation) < .2f)))
                return true;
            if (!_target || _target.width != width)
            {
                ReleaseTarget();
                _target = new RenderTexture(width, Height, 24, RenderTextureFormat.DefaultHDR)
                {
                    name = "Bank reflection", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            if (!_camera)
            {
                var holder = new GameObject("Bank reflection camera") { hideFlags = HideFlags.HideAndDontSave };
                _camera = holder.AddComponent<Camera>();
                _camera.enabled = false;
            }
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = _target };
            _camera.CopyFrom(source);
            _camera.enabled = false;
            _camera.targetTexture = _target;
            _supported = RenderPipeline.SupportsRenderRequest(_camera, request);
            if (!_supported)
            {
                Hide();
                return false;
            }
            _camera.cameraType = CameraType.Reflection;
            _camera.aspect = aspect;
            _camera.rect = new Rect(0f, 0f, 1f, 1f);
            _camera.allowMSAA = false;
            _camera.allowDynamicResolution = false;
            _camera.useOcclusionCulling = false;
            _camera.ResetProjectionMatrix();
            _camera.ResetCullingMatrix();
            var data = _camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false;
            data.requiresColorOption = CameraOverrideOption.Off;
            data.requiresDepthOption = CameraOverrideOption.Off;

            var mirror = Matrix4x4.identity;
            float distance = Vector3.Dot(_normal, _point);
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                    mirror[row, column] -= 2f * _normal[row] * _normal[column];
                mirror[row, 3] = 2f * distance * _normal[row];
            }
            _camera.transform.SetPositionAndRotation(mirror.MultiplyPoint(position),
                Quaternion.LookRotation(Vector3.Reflect(source.transform.forward, _normal), Vector3.Reflect(source.transform.up, _normal)));
            Matrix4x4 mirrorView = source.worldToCameraMatrix * mirror;
            _camera.worldToCameraMatrix = mirrorView;
            Vector3 clipPoint = mirrorView.MultiplyPoint(_point - .04f * _normal);
            Vector3 clipNormal = mirrorView.MultiplyVector(_normal);
            _camera.projectionMatrix = _camera.CalculateObliqueMatrix(new Vector4(
                clipNormal.x, clipNormal.y, clipNormal.z, -Vector3.Dot(clipPoint, clipNormal)));

            var hidden = new bool[_water.Length];
            bool culling = GL.invertCulling;
            try
            {
                for (int i = 0; i < _water.Length; i++)
                {
                    if (!_water[i]) continue;
                    hidden[i] = _water[i].forceRenderingOff;
                    _water[i].forceRenderingOff = true;
                }
                GL.invertCulling = !culling;
                RenderPipeline.SubmitRenderRequest(_camera, request);
            }
            finally
            {
                GL.invertCulling = culling;
                for (int i = 0; i < _water.Length; i++)
                    if (_water[i]) _water[i].forceRenderingOff = hidden[i];
            }
            Matrix4x4 viewProjection = GL.GetGPUProjectionMatrix(_camera.projectionMatrix, true) * mirrorView;
            var plane = new Vector4(_normal.x, _normal.y, _normal.z, -distance);
            _block ??= new MaterialPropertyBlock();
            foreach (MeshRenderer water in _water)
            {
                if (!water) continue;
                // Read first so other per-renderer values (the review's fixed wave phase) stay.
                water.GetPropertyBlock(_block);
                _block.SetTexture(ReflectionTexture, _target);
                _block.SetMatrix(ReflectionMatrix, viewProjection);
                _block.SetVector(ReflectionPlane, plane);
                _block.SetFloat(ReflectionStrength, strength);
                water.SetPropertyBlock(_block);
            }
            _lastRenderTime = now;
            _lastPosition = position;
            _lastRotation = rotation;
            return true;
        }

        private bool FindWater()
        {
            var renderers = new List<MeshRenderer>();
            foreach (MeshFilter filter in GetComponentsInChildren<MeshFilter>(true))
                if (filter.sharedMesh && filter.TryGetComponent(out MeshRenderer renderer)) renderers.Add(renderer);
            _water = renderers.ToArray();
            return _hasRenderers = _water.Length > 0;
        }

        // Weighted least-squares plane y = a x + b z + c through the kept water vertices around focus (world space).
        private void FitPlane(Vector3 focus)
        {
            _fittedFocus = focus;
            if (samples == null || samples.Length < 3)
            {
                // Nothing kept: a level plane through the top of the water bounds.
                Bounds bounds = _water[0].bounds;
                foreach (MeshRenderer renderer in _water) bounds.Encapsulate(renderer.bounds);
                _point = bounds.center + Vector3.up * bounds.extents.y;
                _normal = Vector3.up;
                PlaneRms = bounds.extents.y;
                return;
            }
            Matrix4x4 toWorld = transform.localToWorldMatrix;
            float inverseRadius = 1f / (FocusRadius * FocusRadius);
            double n = 0, sx = 0, sy = 0, sz = 0, sxx = 0, szz = 0, sxz = 0, sxy = 0, szy = 0;
            // The second pass, when no water lies near the focus, weighs the whole reach evenly.
            for (int pass = 0; pass < 2 && n < 1e-3; pass++)
            {
                n = sx = sy = sz = sxx = szz = sxz = sxy = szy = 0;
                foreach (Vector3 sample in samples)
                {
                    Vector3 p = toWorld.MultiplyPoint3x4(sample);
                    if (_stageOffset != null) p.y += _stageOffset(p.z);
                    float dx = p.x - focus.x, dz = p.z - focus.z;
                    double w = pass == 0 ? System.Math.Exp(-(dx * dx + dz * dz) * inverseRadius) : 1.0;
                    if (w < 1e-4) continue;
                    n += w; sx += w * p.x; sy += w * p.y; sz += w * p.z;
                    sxx += w * p.x * p.x; szz += w * p.z * p.z; sxz += w * p.x * p.z; sxy += w * p.x * p.y; szy += w * p.z * p.y;
                }
            }
            double mx = sx / n, my = sy / n, mz = sz / n;
            double cxx = sxx / n - mx * mx, czz = szz / n - mz * mz, cxz = sxz / n - mx * mz;
            double cxy = sxy / n - mx * my, czy = szy / n - mz * my;
            double determinant = cxx * czz - cxz * cxz;
            double a = 0, b = 0;
            if (determinant > 1e-6)
            {
                a = (cxy * czz - czy * cxz) / determinant;
                b = (czy * cxx - cxy * cxz) / determinant;
            }
            _point = new Vector3((float)mx, (float)my, (float)mz);
            _normal = new Vector3((float)-a, 1f, (float)-b).normalized;
            double squares = 0, weights = 0;
            foreach (Vector3 sample in samples)
            {
                Vector3 p = toWorld.MultiplyPoint3x4(sample);
                if (_stageOffset != null) p.y += _stageOffset(p.z);
                float dx = p.x - focus.x, dz = p.z - focus.z;
                double w = System.Math.Exp(-(dx * dx + dz * dz) * inverseRadius);
                double d = Vector3.Dot(_normal, p - _point);
                squares += w * d * d;
                weights += w;
            }
            PlaneRms = weights > 1e-6 ? (float)System.Math.Sqrt(squares / weights) : 0f;
        }

        private void Hide()
        {
            if (_water.Length == 0) return;
            _block ??= new MaterialPropertyBlock();
            foreach (MeshRenderer water in _water)
            {
                if (!water) continue;
                water.GetPropertyBlock(_block);
                _block.SetFloat(ReflectionStrength, 0f);
                water.SetPropertyBlock(_block);
            }
        }

        private void ReleaseTarget()
        {
            if (!_target) return;
            if (_camera) _camera.targetTexture = null;
            _target.Release();
            Release(_target);
            _target = null;
        }

        private static void Release(Object target)
        {
            if (!target) return;
            if (Application.isPlaying) Destroy(target);
            else DestroyImmediate(target);
        }
    }
}
