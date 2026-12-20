using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BusGame.UI
{
    /// <summary>
    /// Zero-dependency multi-touch + mouse UI input module.
    /// Does NOT depend on InputManager axes ("Horizontal", "Vertical", "Submit", "Cancel"),
    /// ensuring Android UI buttons, sliders, steering wheels, pedals, and input fields
    /// always respond to touch on every device and headless CI build.
    /// </summary>
    [RequireComponent(typeof(EventSystem))]
    public class TouchSafeInputModule : PointerInputModule
    {
        private readonly Dictionary<int, PointerEventData> _activePointers = new Dictionary<int, PointerEventData>();
        private readonly List<RaycastResult> _raycastCache = new List<RaycastResult>();

        public override bool IsModuleSupported() => true;
        public override bool ShouldActivateModule() => true;

        public override void ActivateModule()
        {
            base.ActivateModule();
        }

        public override void DeactivateModule()
        {
            base.DeactivateModule();
            ClearSelection();
        }

        public override void Process()
        {
            // Prefer real hardware touches on Android/iOS; fall back to mouse in Editor/desktop
            if (Input.touchCount > 0)
            {
                for (int i = 0; i < Input.touchCount; i++)
                {
                    Touch touch = Input.GetTouch(i);
                    ProcessTouch(touch);
                }
            }
            else
            {
                ProcessMouse();
            }
        }

        private void ProcessTouch(Touch touch)
        {
            int id = touch.fingerId;
            if (!_activePointers.TryGetValue(id, out PointerEventData data))
            {
                data = new PointerEventData(eventSystem) { pointerId = id };
                _activePointers[id] = data;
            }

            data.position = touch.position;
            data.delta = touch.deltaPosition;
            data.button = PointerEventData.InputButton.Left;

            if (touch.phase == TouchPhase.Began)
            {
                HandlePointerDown(data);
            }
            else if (touch.phase == TouchPhase.Moved || touch.phase == TouchPhase.Stationary)
            {
                HandlePointerMove(data);
            }
            else if (touch.phase == TouchPhase.Ended || touch.phase == TouchPhase.Canceled)
            {
                HandlePointerUp(data, canceled: touch.phase == TouchPhase.Canceled);
                _activePointers.Remove(id);
            }
        }

        private void ProcessMouse()
        {
            const int mouseId = kMouseLeftId;
            if (!_activePointers.TryGetValue(mouseId, out PointerEventData data))
            {
                data = new PointerEventData(eventSystem) { pointerId = mouseId };
                _activePointers[mouseId] = data;
            }

            Vector2 prevPos = data.position;
            data.position = Input.mousePosition;
            data.delta = data.position - prevPos;
            data.button = PointerEventData.InputButton.Left;

            if (Input.GetMouseButtonDown(0))
            {
                HandlePointerDown(data);
            }
            else if (Input.GetMouseButton(0))
            {
                HandlePointerMove(data);
            }
            else if (Input.GetMouseButtonUp(0))
            {
                HandlePointerUp(data, canceled: false);
            }
        }

        private void HandlePointerDown(PointerEventData data)
        {
            _raycastCache.Clear();
            eventSystem.RaycastAll(data, _raycastCache);
            data.pointerCurrentRaycast = FindFirstRaycast(_raycastCache);
            data.pointerPressRaycast = data.pointerCurrentRaycast;
            data.pressPosition = data.position;
            data.eligibleForClick = true;
            data.dragging = false;

            GameObject hitGo = data.pointerCurrentRaycast.gameObject;
            if (hitGo == null)
            {
                eventSystem.SetSelectedGameObject(null, data);
                return;
            }

            GameObject newPressed = ExecuteEvents.ExecuteHierarchy(hitGo, data, ExecuteEvents.pointerDownHandler);
            if (newPressed == null)
            {
                newPressed = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hitGo);
            }

            data.pointerPress = newPressed;
            data.rawPointerPress = hitGo;

            data.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(hitGo);
            if (data.pointerDrag != null)
            {
                ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.initializePotentialDrag);
            }

            GameObject selectHandler = ExecuteEvents.GetEventHandler<ISelectHandler>(hitGo);
            if (selectHandler != null)
            {
                eventSystem.SetSelectedGameObject(selectHandler, data);
            }
            else
            {
                eventSystem.SetSelectedGameObject(null, data);
            }
        }

        private void HandlePointerMove(PointerEventData data)
        {
            if (data.pointerDrag == null) return;

            if (!data.dragging)
            {
                float moveSq = (data.position - data.pressPosition).sqrMagnitude;
                float threshold = eventSystem.pixelDragThreshold;
                if (moveSq >= threshold * threshold)
                {
                    data.dragging = true;
                    ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.beginDragHandler);
                    if (data.pointerPress != data.pointerDrag)
                    {
                        ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
                        data.eligibleForClick = false;
                        data.pointerPress = null;
                    }
                }
            }

            if (data.dragging)
            {
                ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.dragHandler);
            }
        }

        private void HandlePointerUp(PointerEventData data, bool canceled)
        {
            _raycastCache.Clear();
            eventSystem.RaycastAll(data, _raycastCache);
            data.pointerCurrentRaycast = FindFirstRaycast(_raycastCache);
            GameObject hitGo = data.pointerCurrentRaycast.gameObject;

            if (data.pointerPress != null)
            {
                ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerUpHandler);
            }

            if (!canceled && data.eligibleForClick && data.pointerPress != null)
            {
                GameObject clickHandler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hitGo);
                if (clickHandler == data.pointerPress)
                {
                    ExecuteEvents.Execute(data.pointerPress, data, ExecuteEvents.pointerClickHandler);
                }
            }

            if (data.pointerDrag != null && data.dragging)
            {
                ExecuteEvents.Execute(data.pointerDrag, data, ExecuteEvents.endDragHandler);
            }

            data.eligibleForClick = false;
            data.pointerPress = null;
            data.rawPointerPress = null;
            data.pointerDrag = null;
            data.dragging = false;
        }
    }
}
