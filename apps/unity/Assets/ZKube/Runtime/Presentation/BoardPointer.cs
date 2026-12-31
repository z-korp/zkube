using UnityEngine;
using UnityEngine.EventSystems;

namespace ZKube.Presentation
{
    public sealed class BoardPointer : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler, ICancelHandler
    {
        public BoardController Owner;
        public void OnPointerDown(PointerEventData e) => Owner.BeginDrag(e.pointerId, e.position);
        public void OnDrag(PointerEventData e) => Owner.Drag(e.pointerId, e.position);
        public void OnPointerUp(PointerEventData e) => Owner.EndDrag(e.pointerId, e.position);
        public void OnCancel(BaseEventData e) => Owner.CancelDrag();
        private void OnDisable() { if (Owner != null) Owner.CancelDrag(); }
    }
}
