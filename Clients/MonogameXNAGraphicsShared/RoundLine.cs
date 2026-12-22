// RoundLine.cs
// By Michael D. Anderson
// Version 3.00, Mar 12 2009
//
// A class to efficiently draw thick lines with rounded ends.

#region Using Statements
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
#endregion


namespace RoundLineCode
{

    /// <summary>
    /// Represents a single line segment.  Drawing is handled by the RoundLineManager class.
    /// </summary>
    public partial class RoundLine
    {
        private Vector2 p0; // Begin point of the line
        private Vector2 p1; // End point of the line
        private float rho; // Length of the line
        private float theta; // Angle of the line

        public Vector2 P0
        {
            get => p0;
            set
            {
                p0 = value;
                RecalcRhoTheta();
            }
        }
        public Vector2 P1
        {
            get => p1;
            set
            {
                p1 = value;
                RecalcRhoTheta();
            }
        }
        public float Rho => rho;
        public float Theta => theta;


        public RoundLine(Vector2 p0, Vector2 p1)
        {
            this.p0 = p0;
            this.p1 = p1;
            RecalcRhoTheta();
        }


        public RoundLine(float x0, float y0, float x1, float y1)
        {
            this.p0 = new Vector2(x0, y0);
            this.p1 = new Vector2(x1, y1);
            RecalcRhoTheta();
        }


        protected void RecalcRhoTheta()
        {
            Vector2 delta = P1 - P0;
            rho = delta.Length();
            theta = (float)Math.Atan2(delta.Y, delta.X);
        }

        public override string ToString() => string.Format("{0},{1} - {2},{3} rho:{4} theta:{5}", P0.X, P0.Y, P1.X, P1.Y, Rho, Theta);
    };


    // A "degenerate" RoundLine where both endpoints are equal
    public class Disc : RoundLine
    {
        public Disc(Vector2 p) : base(p, p) { }
        public Disc(float x, float y) : base(x, y, x, y) { }
        public Vector2 Pos
        {
            get => P0;
            set
            {
                P0 = value;
                P1 = value;
            }
        }
    };


    // A vertex type for drawing RoundLines, including an instance index
    struct RoundLineVertex(Vector3 pos, Vector2 norm, Vector2 tex, float index)
    {
        public Vector3 pos = pos;
        public Vector2 rhoTheta = norm;
        public Vector2 scaleTrans = tex;
        public float index = index;
        public static int SizeInBytes = 8 * sizeof(float);

        public static VertexElement[] VertexElements =
            [
                new(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
                new(12, VertexElementFormat.Vector2, VertexElementUsage.Normal, 0),
                new(20, VertexElementFormat.Vector2, VertexElementUsage.TextureCoordinate, 0),
                new(28, VertexElementFormat.Single, VertexElementUsage.TextureCoordinate, 1),
            ];
    }



    /// <summary>
    /// Class to handle drawing a list of RoundLines.
    /// </summary>
    public class RoundLineManager : VikingXNAGraphics.IInitEffect
    {
        protected GraphicsDevice device;
        protected Effect effect;
        protected EffectParameter viewProjMatrixParameter;
        protected EffectParameter instanceDataParameter;
        protected EffectParameter instanceJoinsParameter; //Per-line joint bisector normals (start x, y, end x, y), see JoinOf
        protected EffectParameter timeParameter;
        protected EffectParameter lineRadiusParameter;
        protected EffectParameter lineColorParameter;
        protected EffectParameter blurThresholdParameter;
        protected EffectParameter textureParameter;
        protected EffectParameter dashLengthParameter;
        protected EffectParameter minTextureCoordinateParameter; //The texture coordinate at the start of the curve
        protected EffectParameter maxTextureCoordinateParameter; //The texture coordinate at the end of the curve
        protected EffectParameter instanceShapeParameter; //Per-line (start radius, end radius, waist half width, unused) for the Pinched technique
        protected EffectParameter pinchedDrawCapsParameter;
        protected EffectParameter pinchedWaistOpacityParameter;
        protected EffectParameter pinchedBorderColorParameter;
        protected EffectParameter pinchedBorderPixelsParameter;
        protected EffectParameter pinchedShadowColorParameter;
        protected EffectParameter pinchedShadowPixelsParameter;
        protected EffectParameter pinchedShadowWorldParameter;
        protected VertexBuffer vb;
        protected IndexBuffer ib;
        protected VertexDeclaration vdecl;
        protected int MaxInstancesPerBatch = 200;
        protected int numVertices;
        protected int numIndices;
        protected int numPrimitivesPerInstance;
        protected int numPrimitives;
        protected int bytesPerVertex;
        protected Vector4[] translationData;
        protected Vector4[] joinData;
        protected Vector4[] shapeData;

        //public int NumLinesDrawn;
        /// <summary>
        /// Starting value of <see cref="DefaultBlurThreshold"/> for round lines and round curves: the fraction of the line's
        /// radius past which the shader fades the edge. PROVISIONAL: no recorded source (it matches the RoundLine XNA sample
        /// this code descends from, unverified); comparing edge smoothness at nearby values would settle it.
        /// </summary>
        public const float InitialBlurThreshold = 0.97f;

        public float DefaultBlurThreshold = InitialBlurThreshold;

        public float DashLength
        {
            get => this.dashLengthParameter.GetValueSingle();
            set => this.dashLengthParameter.SetValue(value);
        }

        /// <summary>
        /// Indicates if the draw function of this line manager expects HSL colors or RGB colors
        /// </summary>
        public virtual bool UseHSLColor => false;

        public virtual void Init(GraphicsDevice device, ContentManager content)
        {
            this.device = device;
            effect = content.Load<Effect>("RoundLine");
            LoadParameters(effect);
            CreateRoundLineMesh();
        }

        /// <summary>
        /// Initialize to use HSV overlay onto a background texture
        /// </summary>
        /// <param name="device"></param>
        /// <param name="content"></param>
        public void InitHSV(GraphicsDevice device, ContentManager content)
        {
            this.device = device;
            effect = content.Load<Effect>("RoundLineHSV");
            LoadParameters(effect);
            CreateRoundLineMesh();
        }

        protected void LoadParameters(Effect e)
        {
            viewProjMatrixParameter = e.Parameters["viewProj"];
            instanceDataParameter = e.Parameters["instanceData"];
            instanceJoinsParameter = e.Parameters["instanceJoins"];
            timeParameter = e.Parameters["time"];
            lineRadiusParameter = e.Parameters["lineRadius"];
            lineColorParameter = e.Parameters["lineColor"];
            blurThresholdParameter = e.Parameters["blurThreshold"];
            textureParameter = e.Parameters["Texture"];
            dashLengthParameter = e.Parameters["dashLength"];
            minTextureCoordinateParameter = e.Parameters["texture_x_min"];
            maxTextureCoordinateParameter = e.Parameters["texture_x_max"];
            instanceShapeParameter = e.Parameters["instanceShape"];
            pinchedDrawCapsParameter = e.Parameters["pinchedDrawCaps"];
            pinchedWaistOpacityParameter = e.Parameters["pinchedWaistOpacity"];
            pinchedBorderColorParameter = e.Parameters["pinchedBorderColor"];
            pinchedBorderPixelsParameter = e.Parameters["pinchedBorderPixels"];
            pinchedShadowColorParameter = e.Parameters["pinchedShadowColor"];
            pinchedShadowPixelsParameter = e.Parameters["pinchedShadowPixels"];
            pinchedShadowWorldParameter = e.Parameters["pinchedShadowWorld"];
        }

        /// <summary>True when the loaded effect has the Pinched technique (RoundLineHSV does, RoundLine does not).</summary>
        public bool SupportsPinched => instanceShapeParameter is not null && IsTechnique("Pinched");

        public string[] TechniqueNames
        {
            get
            {
                string[] names = new string[effect.Techniques.Count];
                int index = 0;
                foreach (EffectTechnique technique in effect.Techniques)
                    names[index++] = technique.Name;
                return names;
            }
        }

        public bool IsTechnique(string name) => TechniqueNames.Contains(name);

        /// <summary>
        /// Create a mesh for a RoundLine.
        /// </summary>
        /// <remarks>
        /// The RoundLine mesh has 3 sections:
        /// 1.  Two quads, from 0 to 1 (left to right)
        /// 2.  A half-disc, off the left side of the quad
        /// 3.  A half-disc, off the right side of the quad
        ///
        /// The X and Y coordinates of the "normal" encode the rho and theta of each vertex
        /// The "texture" encodes whether to scale and translate the vertex horizontally by length and radius
        /// </remarks>
        protected void CreateRoundLineMesh()
        {
            const int primsPerCap = 9; // A higher primsPerCap produces rounder endcaps at the cost of more vertices
            const int verticesPerCap = primsPerCap * 2 + 2;
            const int primsPerCore = 4;
            const int verticesPerCore = 8;
            const float pi2 = MathHelper.PiOver2;
            const float threePi2 = 3 * pi2;

            numVertices = verticesPerCore * MaxInstancesPerBatch;
            numVertices = (verticesPerCore + verticesPerCap + verticesPerCap) * MaxInstancesPerBatch;
            numPrimitivesPerInstance = primsPerCore + primsPerCap + primsPerCap;
            numPrimitives = numPrimitivesPerInstance * MaxInstancesPerBatch;
            numIndices = 3 * numPrimitives;
            short[] indices = new short[numIndices];
            bytesPerVertex = RoundLineVertex.SizeInBytes;
            RoundLineVertex[] tri = new RoundLineVertex[numVertices];
            translationData = new Vector4[MaxInstancesPerBatch]; // Used in Draw()
            joinData = new Vector4[MaxInstancesPerBatch]; // Used in Draw(); zero (no joints) until a batch fills it
            shapeData = new Vector4[MaxInstancesPerBatch]; // Used in DrawPinched()

            int iv = 0;
            int ii = 0;
            int iVertex;
            int iIndex;
            for (int instance = 0; instance < MaxInstancesPerBatch; instance++)
            {
                // core vertices
                iVertex = iv;
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, -1.0f, 0), new Vector2(1, threePi2), new Vector2(0, 0), instance);
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, -1.0f, 0), new Vector2(1, threePi2), new Vector2(0, 1f), instance);
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, 0.0f, 0), new Vector2(0, threePi2), new Vector2(0, 1f), instance);
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, 0.0f, 0), new Vector2(0, threePi2), new Vector2(0, 0), instance);
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, 0.0f, 0), new Vector2(0, pi2), new Vector2(0, 1f), instance);
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, 0.0f, 0), new Vector2(0, pi2), new Vector2(0, 0), instance);
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, 1.0f, 0), new Vector2(1, pi2), new Vector2(0, 1f), instance);
                tri[iv++] = new RoundLineVertex(new Vector3(0.0f, 1.0f, 0), new Vector2(1, pi2), new Vector2(0, 0), instance);

                // core indices
                indices[ii++] = (short)(iVertex + 0);
                indices[ii++] = (short)(iVertex + 1);
                indices[ii++] = (short)(iVertex + 2);
                indices[ii++] = (short)(iVertex + 2);
                indices[ii++] = (short)(iVertex + 3);
                indices[ii++] = (short)(iVertex + 0);

                indices[ii++] = (short)(iVertex + 4);
                indices[ii++] = (short)(iVertex + 6);
                indices[ii++] = (short)(iVertex + 5);
                indices[ii++] = (short)(iVertex + 6);
                indices[ii++] = (short)(iVertex + 7);
                indices[ii++] = (short)(iVertex + 5);

                //Create discs that cap the line
                float deltaTheta = MathHelper.Pi / primsPerCap;

                // left halfdisc
                iVertex = iv;
                iIndex = ii;
                for (int i = 0; i < primsPerCap + 1; i++)
                {
                    float theta0 = MathHelper.PiOver2 + i * deltaTheta;
                    float theta1 = theta0 + deltaTheta / 2;
                    // even-numbered indices are at the center of the halfdisc
                    tri[iVertex + 0] = new RoundLineVertex(new Vector3(0, 0, 0), new Vector2(0, theta1), new Vector2(0, 0), instance);

                    // odd-numbered indices are at the perimeter of the halfdisc
                    float x = (float)Math.Cos(theta0);
                    float y = (float)Math.Sin(theta0);
                    tri[iVertex + 1] = new RoundLineVertex(new Vector3(x, y, 0), new Vector2(1, theta0), new Vector2(1, 0), instance);

                    if (i < primsPerCap)
                    {
                        // indices follow this pattern: (0, 1, 3), (2, 3, 5), (4, 5, 7), ...
                        indices[iIndex + 0] = (short)(iVertex + 0);
                        indices[iIndex + 1] = (short)(iVertex + 1);
                        indices[iIndex + 2] = (short)(iVertex + 3);
                        iIndex += 3;
                        ii += 3;
                    }
                    iVertex += 2;
                    iv += 2;
                }

                // right halfdisc
                for (int i = 0; i < primsPerCap + 1; i++)
                {
                    float theta0 = 3 * MathHelper.PiOver2 + i * deltaTheta;
                    float theta1 = theta0 + deltaTheta / 2;
                    //                    float theta2 = theta0 + deltaTheta;
                    // even-numbered indices are at the center of the halfdisc
                    tri[iVertex + 0] = new RoundLineVertex(new Vector3(0, 0, 0), new Vector2(0, theta1), new Vector2(0, 1), instance);

                    // odd-numbered indices are at the perimeter of the halfdisc
                    float x = (float)Math.Cos(theta0);
                    float y = (float)Math.Sin(theta0);
                    tri[iVertex + 1] = new RoundLineVertex(new Vector3(x, y, 0), new Vector2(1, theta0), new Vector2(1, 1), instance);

                    if (i < primsPerCap)
                    {
                        // indices follow this pattern: (0, 1, 3), (2, 3, 5), (4, 5, 7), ...
                        indices[iIndex + 0] = (short)(iVertex + 0);
                        indices[iIndex + 1] = (short)(iVertex + 1);
                        indices[iIndex + 2] = (short)(iVertex + 3);
                        iIndex += 3;
                        ii += 3;
                    }
                    iVertex += 2;
                    iv += 2;
                }
            }


            vdecl = new VertexDeclaration(RoundLineVertex.VertexElements);
            vb = new VertexBuffer(device, vdecl, numVertices * bytesPerVertex, BufferUsage.None);
            vb.SetData<RoundLineVertex>(tri);

            ib = new IndexBuffer(device, IndexElementSize.SixteenBits, numIndices * 2, BufferUsage.None);
            ib.SetData<short>(indices);
        }


        /// <summary>
        /// Compute a reasonable "BlurThreshold" value to use when drawing RoundLines.
        /// See how wide lines of the specified radius will be (in pixels) when drawn
        /// to the back buffer.  Then apply an empirically-determined mapping to get
        /// a good BlurThreshold for such lines.
        /// </summary>
        public static float ComputeBlurThreshold(float lineRadius, Matrix viewProjMatrix, float viewportWidth)
        {
            Vector4 lineRadiusTestBase = new(0, 0, 0, 1);
            Vector4 lineRadiusTest = new(lineRadius, 0, 0, 1);
            Vector4 delta = lineRadiusTest - lineRadiusTestBase;
            Vector4 output = Vector4.Transform(delta, viewProjMatrix);
            output.X *= viewportWidth;

            double newBlur = 0.125 * Math.Log(output.X) + 0.4;

            return MathHelper.Clamp((float)newBlur, 0.5f, 0.99f);
        }


        /// <summary>
        /// Draw a single RoundLine.  Usually you want to draw a list of RoundLines
        /// at a time instead for better performance.
        /// </summary>
        public virtual void Draw(RoundLine roundLine, float lineRadius, Color lineColor, Matrix viewProjMatrix,
            float time, string techniqueName)
        {
            device.SetVertexBuffer(vb);
            device.Indices = ib;

            viewProjMatrixParameter.SetValue(viewProjMatrix);
            timeParameter.SetValue(time);

            effect.CurrentTechnique = techniqueName is null ? effect.Techniques["Standard"] : effect.Techniques[techniqueName];
            VikingXNAGraphics.FrameRequests.RequestIfAnimated(techniqueName);

            VikingXNAGraphics.DeviceStateManager.SaveDeviceState(this.device);

            DrawOnConfiguredDevice(roundLine, lineRadius, lineColor, DefaultBlurThreshold);

            VikingXNAGraphics.DeviceStateManager.RestoreDeviceState(this.device);

            device.SetVertexBuffer(null);
            device.Indices = null;
        }

        public void Draw(RoundLine[] roundLines, float[] lineRadius, Color[] lineColor, Matrix viewProjMatrix,
            float time, string techniqueName)
        {
            device.SetVertexBuffer(vb);
            device.Indices = ib;

            viewProjMatrixParameter.SetValue(viewProjMatrix);
            timeParameter.SetValue(time);

            effect.CurrentTechnique = techniqueName is null ? effect.Techniques["Standard"] : effect.Techniques[techniqueName];
            VikingXNAGraphics.FrameRequests.RequestIfAnimated(techniqueName);

            VikingXNAGraphics.DeviceStateManager.SaveDeviceState(this.device);

            for (int i = 0; i < roundLines.Length; i++)
            {
                DrawOnConfiguredDevice(roundLines[i], lineRadius[i], lineColor[i], this.DefaultBlurThreshold);
            }

            VikingXNAGraphics.DeviceStateManager.RestoreDeviceState(this.device);

            device.SetVertexBuffer(null);
            device.Indices = null;
        }

        private void DrawOnConfiguredDevice(RoundLine roundLine, float lineRadius, Color lineColor, double BlurThreshold)
        {
            lineColorParameter.SetValue(lineColor.ToVector4());
            lineRadiusParameter.SetValue(lineRadius);
            blurThresholdParameter.SetValue(DefaultBlurThreshold);

            int iData = 0;
            joinData[iData] = Vector4.Zero; // a lone line has no joints
            translationData[iData++] = new Vector4(roundLine.P0.X,
                                                 roundLine.P0.Y,
                                                 roundLine.Rho,
                                                 roundLine.Theta);
            instanceDataParameter.SetValue(translationData);
            instanceJoinsParameter?.SetValue(joinData);

            foreach (EffectPass pass in effect.CurrentTechnique.Passes)
            {

                pass.Apply();

                int numInstancesThisDraw = 1;
                device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, numPrimitivesPerInstance * numInstancesThisDraw);
            }
            //NumLinesDrawn += numInstancesThisDraw;
        }


        /// <summary>
        /// Draw a list of Lines in batches, up to the maximum number of instances for the shader.
        /// </summary>
        public void Draw(IEnumerable<RoundLine> roundLines, float lineRadius, Color lineColor, Matrix viewProjMatrix,
            float time, Texture2D texture)
        {
            textureParameter.SetValue(texture);
            Draw(roundLines, lineRadius, lineColor, viewProjMatrix, time, "Textured");
        }

        /// <summary>
        /// Draw a list of Lines in batches, up to the maximum number of instances for the shader.
        /// </summary>
        public void Draw(IEnumerable<RoundLine> roundLines, float lineRadius, Color lineColor, Matrix viewProjMatrix,
            float time, string techniqueName)
        {
            device.SetVertexBuffer(vb);
            device.Indices = ib;

            viewProjMatrixParameter.SetValue(viewProjMatrix);
            timeParameter.SetValue(time);
            lineColorParameter.SetValue(lineColor.ToVector4());
            lineRadiusParameter.SetValue(lineRadius);
            blurThresholdParameter.SetValue(DefaultBlurThreshold);

            effect.CurrentTechnique = techniqueName is null ? effect.Techniques["Standard"] : effect.Techniques[techniqueName];
            VikingXNAGraphics.FrameRequests.RequestIfAnimated(techniqueName);

            int iData = 0;
            int numInstancesThisDraw = 0;
            RoundLine[] lines = roundLines as RoundLine[] ?? roundLines.ToArray();
            for (int i = 0; i < lines.Length; i++)
            {
                RoundLine roundLine = lines[i];
                joinData[iData] = JoinOf(i > 0 ? lines[i - 1] : null, roundLine, i + 1 < lines.Length ? lines[i + 1] : null, lineRadius);
                translationData[iData++] = new Vector4(roundLine.P0.X,
                                                 roundLine.P0.Y,
                                                 roundLine.Rho,
                                                 roundLine.Theta);
                numInstancesThisDraw++;

                if (numInstancesThisDraw == MaxInstancesPerBatch)
                {
                    instanceDataParameter.SetValue(translationData);
                    instanceJoinsParameter?.SetValue(joinData);
                    foreach (EffectPass pass in effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();

                        device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, numPrimitivesPerInstance * numInstancesThisDraw);
                    }

                    //NumLinesDrawn += numInstancesThisDraw;
                    numInstancesThisDraw = 0;
                    iData = 0;
                }
            }

            if (numInstancesThisDraw > 0)
            {
                instanceDataParameter.SetValue(translationData);
                instanceJoinsParameter?.SetValue(joinData);
                foreach (EffectPass pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();

                    device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, numPrimitivesPerInstance * numInstancesThisDraw);
                }

                numInstancesThisDraw = 0;
                //NumLinesDrawn += numInstancesThisDraw;
            }

        }

        /// <summary>
        /// The joints of <paramref name="line"/> with the lines drawn just before and after it, for the shader's
        /// <c>instanceJoins</c>: (start normal x, y, end normal x, y) in the line's model space (x along it from P0). Each is
        /// the unit normal of the bisector between the two lines' directions, or zero where there is no joint (no
        /// neighbour, the ends do not meet, a zero-length line, or a turn too sharp to cut safely). The line keeps the pixels on its own side
        /// of each bisector and its neighbour the rest, so a translucent polyline blends each pixel once; the two round ends
        /// still make one round join.
        /// </summary>
        public static Vector4 JoinOf(RoundLine previous, RoundLine line, RoundLine next, float lineRadius)
        {
            if (line.Rho <= 0)
                return Vector4.Zero;

            float tolerance = Math.Max(lineRadius * 1e-3f, 1e-6f);
            float cos = (float)Math.Cos(line.Theta), sin = (float)Math.Sin(line.Theta);

            // The bisector normal for the direction of the other line, in this line's frame: (1, 0) + that direction, unit.
            // The cut reaches lineRadius * tan(turn / 2) along each line from the joint; where a turn is sharper than 90
            // degrees or either line is shorter than that, the neighbour may not cover what is cut and a gap would open,
            // so that joint keeps the overlap instead. Both lines must decide alike, so they clip together or not at all:
            // the test uses the world-space dot and cross of the two directions, which round the same from either side.
            Vector2 lineDirection = (line.P1 - line.P0) / line.Rho;
            Vector2 BisectorNormal(RoundLine other)
            {
                if (other.Rho <= 0)
                    return Vector2.Zero;

                Vector2 direction = (other.P1 - other.P0) / other.Rho;
                float dot = Vector2.Dot(lineDirection, direction);
                float cross = Math.Abs(lineDirection.X * direction.Y - lineDirection.Y * direction.X);
                if (dot < 0 || Math.Min(line.Rho, other.Rho) < lineRadius * cross / (1 + dot))
                    return Vector2.Zero;

                Vector2 local = new(direction.X * cos + direction.Y * sin, -direction.X * sin + direction.Y * cos);

                Vector2 sum = new(1 + local.X, local.Y);
                return sum / sum.Length();
            }

            Vector2 start = previous is not null && Vector2.DistanceSquared(previous.P1, line.P0) <= tolerance * tolerance
                ? BisectorNormal(previous) : Vector2.Zero;
            Vector2 end = next is not null && Vector2.DistanceSquared(line.P1, next.P0) <= tolerance * tolerance
                ? BisectorNormal(next) : Vector2.Zero;
            return new Vector4(start.X, start.Y, end.X, end.Y);
        }

        /// <summary>
        /// Draws lines that narrow from the radius at each end to a waist, with the Pinched technique, in batches.
        /// <paramref name="shapes"/> holds one (start radius, end radius, waist half width, 0) per line, in world units;
        /// each side reaches the waist one diameter of its end from that end's centre.
        /// <paramref name="drawCaps"/> draws a round end the size of each radius beyond the line's ends.
        /// <paramref name="waistOpacity"/> is the waist's opacity as a fraction of the full width's; alpha fades linearly between them.
        /// <paramref name="borderColor"/> and <paramref name="borderPixels"/> draw a border that wide, in screen pixels, just inside
        /// the outline. A width of 0 draws no border.
        /// <paramref name="shadowColor"/> and <paramref name="shadowPixels"/> draw a shadow outside the outline that fades to nothing
        /// that many screen pixels out, as opaque as the line and fading toward the waist with it. A width of 0 draws no shadow.
        /// <paramref name="worldUnitsPerPixel"/> is the size of a screen pixel in world units, so the lines can be widened to
        /// make room for the shadow.
        /// Both colours are plain RGB, not HCL, even for the HSL manager, and should be opaque.
        /// </summary>
        public void DrawPinched(IReadOnlyList<RoundLine> roundLines, IReadOnlyList<Vector4> shapes, Color lineColor,
            Matrix viewProjMatrix, float time, bool drawCaps, float waistOpacity, Color borderColor = default, float borderPixels = 0,
            Color shadowColor = default, float shadowPixels = 0, float worldUnitsPerPixel = 0)
        {
            if (roundLines.Count != shapes.Count)
                throw new ArgumentException("Every line needs a shape", nameof(shapes));
            if (roundLines.Count == 0 || !SupportsPinched)
                return;

            device.SetVertexBuffer(vb);
            device.Indices = ib;

            viewProjMatrixParameter.SetValue(viewProjMatrix);
            timeParameter?.SetValue(time);
            lineColorParameter.SetValue(lineColor.ToVector4());
            pinchedDrawCapsParameter?.SetValue(drawCaps ? 1f : 0f);
            pinchedWaistOpacityParameter?.SetValue(waistOpacity);
            pinchedBorderColorParameter?.SetValue(borderColor.ToVector4());
            pinchedBorderPixelsParameter?.SetValue(borderPixels);
            pinchedShadowColorParameter?.SetValue(shadowColor.ToVector4());
            pinchedShadowPixelsParameter?.SetValue(shadowPixels);
            pinchedShadowWorldParameter?.SetValue(shadowPixels * worldUnitsPerPixel);

            effect.CurrentTechnique = effect.Techniques["Pinched"];

            int start = 0;
            while (start < roundLines.Count)
            {
                int count = Math.Min(MaxInstancesPerBatch, roundLines.Count - start);
                for (int i = 0; i < count; i++)
                {
                    RoundLine roundLine = roundLines[start + i];
                    translationData[i] = new Vector4(roundLine.P0.X, roundLine.P0.Y, roundLine.Rho, roundLine.Theta);
                    shapeData[i] = shapes[start + i];
                }

                instanceDataParameter.SetValue(translationData);
                instanceShapeParameter.SetValue(shapeData);
                foreach (EffectPass pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, numPrimitivesPerInstance * count);
                }

                start += count;
            }
        }

        /// <summary>
        /// Releases GPU mesh buffers. DeviceEffectsStore calls this on device reset.
        /// </summary>
        public void Dispose()
        {
            VikingXNAGraphics.EffectManagerLifetime.DisposeOwnedBuffers(ref vb, ref ib, ref vdecl);
        }

    }

    public class LumaOverlayRoundLineManager : RoundLineManager
    {
        private EffectParameter _BackgroundTexture;
        private EffectParameter _RenderTargetSize;

        public override bool UseHSLColor => true;

        public Texture LumaTexture
        {
            set => _BackgroundTexture.SetValue(value);
        }

        public Viewport RenderTargetSize
        {
            set => _RenderTargetSize.SetValue(new Vector2(value.Width, value.Height));
        }

        public override void Init(GraphicsDevice device, ContentManager content)
        {
            this.device = device;
            effect = content.Load<Effect>("RoundLineHSV");
            _BackgroundTexture = effect.Parameters["BackgroundTexture"];
            _RenderTargetSize = effect.Parameters["RenderTargetSize"];
            LoadParameters(effect);
            CreateRoundLineMesh();
        }
    }
}
