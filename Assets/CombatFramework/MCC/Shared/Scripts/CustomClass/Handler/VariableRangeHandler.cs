using UnityEngine;

namespace SoftKitty
{
    public class VariableRangeHandler : Handler
    {
        public float targetValue(GraphRuntimeState _runtime)
        {
            return inputPort.Count > 0 && inputPort[0].connectedNodes.Count > 0
                ? GetVariableValue(inputPort[0].connectedNodes[0], _runtime)
                : 0f;
        }

        public float lowerBound(GraphRuntimeState _runtime)
        {
            return inputPort.Count > 1 && inputPort[1].connectedNodes.Count > 0
                ? GetVariableValue(inputPort[1].connectedNodes[0], _runtime)
                : 0f;
        }

        public float upperBound(GraphRuntimeState _runtime)
        {
            return inputPort.Count > 2 && inputPort[2].connectedNodes.Count > 0
                ? GetVariableValue(inputPort[2].connectedNodes[0], _runtime)
                : 0f;
        }

        public enum BoundaryModes
        {
            Closed = 0,              // [A, B]: A <= X && X <= B
            Open = 1,                // (A, B): A < X && X < B
            LeftClosedRightOpen = 2, // [A, B): A <= X && X < B
            LeftOpenRightClosed = 3  // (A, B]: A < X && X <= B
        }

        public enum RangeScopes
        {
            Inside = 0,
            Outside = 1
        }

        public BoundaryModes boundaryMode;
        public RangeScopes rangeScope;

        public VariableRangeHandler() { }

        public VariableRangeHandler(Handler _baseClass) : base(_baseClass) { }

        public VariableRangeHandler InitHandler(Handler _baseClass)
        {
            var _newObj = new VariableRangeHandler(_baseClass);
            _newObj.boundaryMode = _baseClass.IntValues != null && _baseClass.IntValues.Count > 0
                ? (BoundaryModes)_baseClass.IntValues[0]
                : BoundaryModes.Closed;
            _newObj.rangeScope = _baseClass.IntValues != null && _baseClass.IntValues.Count > 1
                ? (RangeScopes)_baseClass.IntValues[1]
                : RangeScopes.Inside;
            return _newObj;
        }

        public static bool Evaluate(float x, float a, float b, BoundaryModes boundary, RangeScopes scope)
        {
            if (float.IsNaN(x) || float.IsNaN(a) || float.IsNaN(b)) return false;
            bool inside = boundary switch
            {
                BoundaryModes.Closed => x >= a && x <= b,
                BoundaryModes.Open => x > a && x < b,
                BoundaryModes.LeftClosedRightOpen => x >= a && x < b,
                BoundaryModes.LeftOpenRightClosed => x > a && x <= b,
                _ => false
            };
            return scope == RangeScopes.Outside ? !inside : inside;
        }

        private bool _result;

        public override void Update(GraphRuntimeState _runtime)
        {
            float x = targetValue(_runtime);
            float a = lowerBound(_runtime);
            float b = upperBound(_runtime);
            _result = Evaluate(x, a, b, boundaryMode, rangeScope);
            SetActive(_runtime, _result);
            if (SGD_Settings.Instance.DebugLevel >= 3)
                Debug.Log($"<VariableRangeHandler> [Node:{Uid}] -> Condition Update(X={x}, [{a}, {b}], mode={boundaryMode}, scope={rangeScope}) > {_result}");
        }
    }
}
