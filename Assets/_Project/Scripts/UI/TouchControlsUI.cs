using BusGame.Core;
using BusGame.Vehicle;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BusGame.UI
{
    /// <summary>
    /// Touch steering wheel (rotatable drag widget), left/right steer buttons,
    /// and holdable accelerator/brake/horn inputs forwarding into BusInputProvider.
    /// </summary>
    public class TouchSteeringWheel : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private BusInputProvider _input;
        private RectTransform _wheelRect;
        private float _currentAngle;
        private bool _dragging;
        private const float MaxWheelAngle = 150f;

        public void Bind(BusInputProvider input, RectTransform wheelRect)
        {
            _input = input;
            _wheelRect = wheelRect;
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            _dragging = true;
            UpdateWheelFromPointer(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (_dragging) UpdateWheelFromPointer(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _dragging = false;
        }

        private void UpdateWheelFromPointer(PointerEventData eventData)
        {
            if (_wheelRect == null) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_wheelRect, eventData.position, eventData.pressEventCamera, out Vector2 localPt);
            float angle = Mathf.Atan2(localPt.x, localPt.y) * Mathf.Rad2Deg;
            _currentAngle = Mathf.Clamp(angle, -MaxWheelAngle, MaxWheelAngle);
        }

        private void Update()
        {
            if (!_dragging)
            {
                _currentAngle = Mathf.MoveTowards(_currentAngle, 0f, Time.unscaledDeltaTime * 360f);
            }
            if (_wheelRect != null)
            {
                _wheelRect.localRotation = Quaternion.Euler(0f, 0f, -_currentAngle);
            }
            if (_input != null && GameSettings.Current.steeringMode == SteeringInputMode.OnScreenWheel)
            {
                _input.SetUiSteering(_currentAngle / MaxWheelAngle);
            }
        }
    }

    public class HoldableUiButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public System.Action<bool> OnHoldStateChanged;

        public void OnPointerDown(PointerEventData eventData) => OnHoldStateChanged?.Invoke(true);
        public void OnPointerUp(PointerEventData eventData) => OnHoldStateChanged?.Invoke(false);
        public void OnPointerExit(PointerEventData eventData) => OnHoldStateChanged?.Invoke(false);
    }
}
