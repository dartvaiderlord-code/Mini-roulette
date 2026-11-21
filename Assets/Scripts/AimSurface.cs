using System;
using UnityEngine;
using static Carousel.Shapes;

namespace Carousel
{
    // The meshes and their bounds are shared by every player using this model.
    internal sealed class AimSurface
    {
        public struct Instance
        {
            public readonly Transform Node;
            public readonly AimSurface Surface;
            public Instance(Transform node, AimSurface surface) { Node = node; Surface = surface; }
        }

        readonly Vector3[] corners;
        readonly Vector3 low, high;

        public AimSurface(Vector3[] vertices)
        {
            corners = vertices;
            Vector3 min = vertices[0], max = min;
            foreach (var v in vertices)
            {
                min = V(Math.Min(min.x, v.x), Math.Min(min.y, v.y), Math.Min(min.z, v.z));
                max = V(Math.Max(max.x, v.x), Math.Max(max.y, v.y), Math.Max(max.z, v.z));
            }
            low = min;
            high = max;
        }

        static float Dot(Vector3 a, Vector3 b) => a.x*b.x + a.y*b.y + a.z*b.z;
        static Vector3 Cross(Vector3 a, Vector3 b) => V(a.y*b.z-a.z*b.y, a.z*b.x-a.x*b.z, a.x*b.y-a.y*b.x);
        public static float BoxDistance(Vector3 eye, Vector3 ray, Vector3 min, Vector3 max)
        {
            float near = 0, far = float.PositiveInfinity;
            bool Intersects(float start, float dir, float lo, float hi)
            {
                if (Math.Abs(dir) < .000001f) return start >= lo && start <= hi;
                float a = (lo-start)/dir, b = (hi-start)/dir;
                near = Math.Max(near, Math.Min(a,b));
                far = Math.Min(far, Math.Max(a,b));
                return near <= far;
            }
            return Intersects(eye.x, ray.x, min.x, max.x)
                && Intersects(eye.y, ray.y, min.y, max.y)
                && Intersects(eye.z, ray.z, min.z, max.z) ? near : float.PositiveInfinity;
        }

        public float Distance(Vector3 eye, Vector3 ray, float nearest)
        {
            if (BoxDistance(eye, ray, low, high) >= nearest) return nearest;
            for (int i = 0; i < corners.Length; i += 3)
            {
                Vector3 e1 = corners[i+1] - corners[i], e2 = corners[i+2] - corners[i];
                Vector3 normal = Cross(ray, e2);
                float det = Dot(e1, normal);
                if (Math.Abs(det) < 1e-9f) continue;
                Vector3 from = eye - corners[i];
                float u = Dot(from, normal) / det;
                if (u < 0 || u > 1) continue;
                Vector3 q = Cross(from, e1);
                float v = Dot(ray, q) / det;
                if (v < 0 || u + v > 1) continue;
                float t = Dot(e2, q) / det;
                if (t > 0 && t < nearest) nearest = t;
            }
            return nearest;
        }
    }
}
