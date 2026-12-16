using UnityEngine;
namespace CClampGrip
{
    internal static class CapturedPose
    {
        internal static readonly Quaternion BaseWrist = new Quaternion(-0.52990919f, 0.31423953f, 0.77482879f, 0.14173977f);
        internal static readonly Vector3 Offset = new Vector3(-0.03407223f, -0.00504234f, 0.01740837f);
        internal static readonly Quaternion Rotation = new Quaternion(0.11503872f, 0.03088723f, -0.06259274f, 0.99090576f);
        internal static readonly Quaternion[] Bones = {
            new Quaternion(-0.55238980f, 0.37172988f, 0.70638978f, 0.24019991f),
            new Quaternion(0.67010629f, 0.28176844f, 0.09882946f, 0.67955625f),
            new Quaternion(0.18352020f, 0.07449009f, 0.24444027f, 0.94922101f),
            new Quaternion(-0.03836006f, -0.01881003f, 0.36435050f, 0.93028134f),
            new Quaternion(-0.02814003f, -0.24754022f, -0.08259007f, 0.96494085f),
            new Quaternion(0.00417999f, -0.00745998f, 0.29049912f, 0.95683712f),
            new Quaternion(0.00019000f, -0.00055000f, 0.43208200f, 0.90183413f),
            new Quaternion(-0.17317988f, -0.21127985f, 0.13451990f, 0.95250934f),
            new Quaternion(-0.01147006f, 0.00864005f, 0.40870216f, 0.91255480f),
            new Quaternion(0.00018000f, -0.00025000f, 0.60263032f, 0.79802042f),
            new Quaternion(-0.25606078f, -0.18738057f, 0.27256083f, 0.90831274f),
            new Quaternion(-0.02187997f, 0.03021996f, 0.50253940f, 0.86374897f),
            new Quaternion(0.00026000f, -0.00046000f, 0.46213871f, 0.88680756f),
            new Quaternion(-0.39507994f, -0.12223998f, 0.44095993f, 0.79656988f),
            new Quaternion(0.00004000f, -0.00018000f, 0.40474066f, 0.91443151f),
            new Quaternion(0.00032000f, -0.00090000f, 0.28813940f, 0.95758802f),
        };
    }
}
