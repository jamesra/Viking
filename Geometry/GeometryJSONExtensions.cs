using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Geometry.JSON
{
    /// <summary>
    /// Helper methods for serializing and deserializing geometry to JSON
    /// </summary>
    public static class GeometryJSONExtensions
    {
        public static JObject ToJObject(this Polygon poly)
        {
            dynamic obj = new JObject();

            obj.ExteriorRing = poly.ExteriorRing.ToJArray();

            obj.InteriorRings = poly.HasInteriorRings ? new JArray(poly.InteriorRings.Select(ir => ir.ToJArray())) : [];
            return obj;
        }

        public static string ToJSON(this Polygon poly)
        {
            dynamic obj = poly.ToJObject();
            return obj.ToString();
        }

        public static JArray ToJArray(this IEnumerable<IShape2D> input)
        {
            JArray obj = new(input.Select(p => p.ToJObject()));
            return obj;
        }

        public static JObject ToJObject(this Polyline line)
        {
            dynamic obj = new JObject();
            obj.Points = line.Points.ToJArray();
            return obj;
        }

        public static JObject ToJObject(this IShape2D input)
        {
            if (input is Polygon poly)
            {
                return poly.ToJObject();
            }
            else if (input is Polyline polyline)
            {
                return polyline.ToJObject();
            }
            else if (input is LineSegment line)
            {
                return line.ToJObject();
            }
            else if (input is Vector2 vec)
            {
                return vec.ToJObject();
            }
            else if (input is IPoint2D p)
            {
                return p.ToJObject();
            }
            else
            {
                throw new ArgumentException($"Unknown type {input.GetType().Name} cannot be converted to JSON");
            }

        }

        public static JArray ToJArray(this IEnumerable<Polygon> input)
        {
            JArray obj = new(input.Select(p => p.ToJObject()));
            return obj;
        }

        public static string ToJSON(this IEnumerable<Vector2> input)
        {
            JArray obj = input.ToJArray();
            return obj.ToString();
        }

        public static JObject ToJObject(this IPoint2D p)
        {
            dynamic jObj = new JObject();
            jObj.X = p.X;
            jObj.Y = p.Y;
            return jObj;
        }

        public static JArray ToJArray(this IEnumerable<IPoint2D> input)
        {
            JArray obj = new(input.Select(p => p.ToJObject()));
            return obj;
        }

        public static string ToJSON(this IEnumerable<IPoint2D> input)
        {
            JArray obj = input.ToJArray();
            return obj.ToString();
        }

        public static JObject ToJObject(this Vector2 p)
        {
            dynamic jObj = new JObject();
            jObj.X = p.X;
            jObj.Y = p.Y;
            return jObj;
        }

        public static JArray ToJArray(this IEnumerable<Vector2> points) => new JArray(points.Select(p => p.ToJObject()));

        public static JObject ToJObject(this LineSegment p)
        {
            dynamic jObj = new JObject();
            jObj.A = p.A;
            jObj.B = p.B;
            return jObj;
        }

        public static JArray ToJArray(this IEnumerable<LineSegment> lines) => new JArray(lines.Select(p => p.ToJObject()));

        public static Vector2[] PointsFromJSON(string json)
        {
            if (json is null)
                return null;

            JArray obj = JArray.Parse(json);
            return PointsFromJSON(obj);
        }


        public static Vector2[] PointsFromJSON(this JToken points)
        {
            Vector2[] output = [.. points.Select(p => new Vector2(System.Convert.ToDouble(p["X"]), System.Convert.ToDouble((p["Y"]))))];
            return output;
        }

        /// <summary>
        /// Parses the <c>{ ExteriorRing, InteriorRings }</c> object written by <see cref="ToJSON(Polygon)"/>.
        /// </summary>
        /// <returns><c>null</c> when <paramref name="json"/> is <c>null</c>.</returns>
        /// <exception cref="Newtonsoft.Json.JsonReaderException"><paramref name="json"/> is not a JSON object.</exception>
        public static Polygon PolygonFromJSON(string json)
        {
            if (json is null)
                return null;

            return PolygonFromJSON(JObject.Parse(json));
        }

        /// <summary>
        /// Builds a polygon from an object with an <c>ExteriorRing</c> point array and an <c>InteriorRings</c> array of
        /// point arrays, as written by <see cref="ToJObject(Polygon)"/>.
        /// </summary>
        /// <returns><c>null</c> when <paramref name="obj"/> is <c>null</c>.</returns>
        /// <exception cref="ArgumentNullException"><c>ExteriorRing</c> or <c>InteriorRings</c> is missing.</exception>
        /// <exception cref="ArgumentException">The exterior ring or a hole is not a valid closed ring.</exception>
        public static Polygon PolygonFromJSON(JObject obj)
        {
            if (obj is null)
                return null;

            var ExteriorRing = obj["ExteriorRing"];

            Vector2[] ERing = ExteriorRing.PointsFromJSON();

            var InteriorRings = obj["InteriorRings"];
            List<Vector2[]> IRings = [.. InteriorRings.Select(ir => ir.PointsFromJSON())];

            Polygon output = new(ERing, IRings);

            return output;
        }

        public static Polygon[] PolygonsFromJSON(string json)
        {
            if (json is null)
                return null;

            JArray array = JArray.Parse(json);

            List<Polygon> polygonList = [];

            foreach (var token in array)
            {
                Polygon p = PolygonFromJSON(token as JObject);
                polygonList.Add(p);
            }

            return [.. polygonList];
        }

    }
}
