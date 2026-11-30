using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Vastcore.RegionMap
{
    internal sealed class RegionAlpineRiverReflection : IDisposable
    {
        private static readonly int ReflectionTexture = Shader.PropertyToID("_BankReflectionTex");
        private static readonly int ReflectionMatrix = Shader.PropertyToID("_BankReflectionVP");
        private static readonly int ReflectionPlane = Shader.PropertyToID("_BankReflectionPlane");
        private static readonly int ReflectionStrength = Shader.PropertyToID("_BankReflectionStrength");
        private readonly MeshRenderer _water;
        private readonly Material _material;
        private readonly Vector3 _point;
        private readonly Vector3 _normal;
        private readonly Camera _camera;
        private RenderTexture _target;
        private float _lastRenderTime = float.NegativeInfinity;
        private Vector3 _lastPosition;
        private Quaternion _lastRotation;
        private bool _supported = true;

        internal RegionAlpineRiverReflection(MeshRenderer water, Material material, Vector3 point, Vector3 normal)
        {
            _water = water;
            _material = material;
            _point = point;
            _normal = normal;
            _camera = new GameObject("Alpine river bank reflection").AddComponent<Camera>();
            _camera.transform.SetParent(water.transform, false);
            _camera.enabled = false;
        }

        internal bool Refresh(Camera source, float aspect, bool force)
        {
            if (!_supported) return false;
            Vector3 position = source.transform.position;
            Quaternion rotation = source.transform.rotation;
            float elapsed = Time.unscaledTime - _lastRenderTime;
            int width = Mathf.RoundToInt(360f * Mathf.Clamp(aspect, 0.8f, 3f));
            if (!force && _target && _target.width == width)
            {
                if (elapsed < .075f || (elapsed < .5f && (_lastPosition - position).sqrMagnitude < .0025f
                    && Quaternion.Angle(_lastRotation, rotation) < .2f))
                    return true;
            }
            if (!_target || _target.width != width)
            {
                ReleaseTarget();
                _target = new RenderTexture(width, 360, 24, RenderTextureFormat.DefaultHDR)
                {
                    name = "Alpine river reflected banks",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.DontSave,
                };
            }
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = _target };
            _supported = RenderPipeline.SupportsRenderRequest(_camera, request);
            if (!_supported)
            {
                Show(false);
                return false;
            }

            _camera.CopyFrom(source);
            _camera.enabled = false;
            _camera.cameraType = CameraType.Reflection;
            _camera.targetTexture = _target;
            _camera.aspect = aspect;
            _camera.rect = new Rect(0, 0, 1, 1);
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
                Quaternion.LookRotation(Vector3.Reflect(source.transform.forward, _normal),
                    Vector3.Reflect(source.transform.up, _normal)));
            Matrix4x4 mirrorView = source.worldToCameraMatrix * mirror;
            _camera.worldToCameraMatrix = mirrorView;
            Vector3 clipPoint = mirrorView.MultiplyPoint(_point - .04f * _normal);
            Vector3 clipNormal = mirrorView.MultiplyVector(_normal);
            _camera.projectionMatrix = _camera.CalculateObliqueMatrix(new Vector4(
                clipNormal.x, clipNormal.y, clipNormal.z, -Vector3.Dot(clipPoint, clipNormal)));

            bool previousWater = _water.forceRenderingOff;
            bool previousCulling = GL.invertCulling;
            try
            {
                _water.forceRenderingOff = true;
                GL.invertCulling = !previousCulling;
                RenderPipeline.SubmitRenderRequest(_camera, request);
            }
            finally
            {
                GL.invertCulling = previousCulling;
                _water.forceRenderingOff = previousWater;
            }
            _material.SetTexture(ReflectionTexture, _target);
            _material.SetMatrix(ReflectionMatrix, GL.GetGPUProjectionMatrix(_camera.projectionMatrix, true) * mirrorView);
            _material.SetVector(ReflectionPlane, new Vector4(_normal.x, _normal.y, _normal.z, -distance));
            Show(true);
            _lastRenderTime = Time.unscaledTime;
            _lastPosition = position;
            _lastRotation = rotation;
            return true;
        }

        internal void Show(bool visible) => _material.SetFloat(ReflectionStrength, visible && _supported && _target ? 1f : 0f);

        public void Dispose()
        {
            ReleaseTarget();
            if (_camera) UnityEngine.Object.Destroy(_camera.gameObject);
        }

        private void ReleaseTarget()
        {
            if (!_target) return;
            if (_camera) _camera.targetTexture = null;
            _target.Release();
            UnityEngine.Object.Destroy(_target);
        }
    }
}
