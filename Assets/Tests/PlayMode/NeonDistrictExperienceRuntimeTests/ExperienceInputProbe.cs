using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace NeonDistrict.Tests.Experience
{
    // Queue before the next dynamic update. Observe device delivery separately from
    // Update (UI/input), FixedUpdate (motion) and LateUpdate (camera).
    internal sealed class ExperienceInputProbe : IDisposable
    {
        private readonly Keyboard _keyboard = InputSystem.AddDevice<Keyboard>();
        private readonly Mouse _mouse = InputSystem.AddDevice<Mouse>();
        private readonly List<string> _failures;
        private int _keys, _pointer;

        public ExperienceInputProbe(List<string> failures)
        {
            _failures = failures;
            InputSystem.onEvent += Observe;
        }

        private void Observe(InputEventPtr input, InputDevice device)
        {
            if (!input.IsA<StateEvent>()) return;
            if (device == _keyboard) _keys++;
            if (device == _mouse) _pointer++;
        }

        public IEnumerator KeyDown(Key key)
        {
            int before = _keys;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            yield return null;
            if (_keys == before || Keyboard.current != _keyboard || !_keyboard[key].isPressed)
                _failures.Add($"键盘 {key} 帧 {Time.frameCount} 事件 {before}->{_keys}，按下={_keyboard[key].isPressed}");
        }

        public IEnumerator Release()
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
        }

        public IEnumerator Tap(Key key)
        {
            yield return KeyDown(key);
            yield return Release();
        }

        public IEnumerator Look(float delta)
        {
            int before = _pointer;
            InputSystem.QueueStateEvent(_mouse, new MouseState { delta = new Vector2(delta, 0f) });
            yield return null;
            if (_pointer == before || Mouse.current != _mouse || _mouse.delta.x.ReadValue() * delta <= 0f)
                _failures.Add($"环视帧 {Time.frameCount} 事件 {before}->{_pointer}，位移 {_mouse.delta.ReadValue()}");
            yield return null;
        }

        public IEnumerator Click(Button button, string label)
        {
            yield return null;
            Canvas.ForceUpdateCanvases();
            if (!button || !button.isActiveAndEnabled || !button.IsInteractable())
            {
                _failures.Add($"{label} 按钮不可点击，帧 {Time.frameCount}");
                yield break;
            }
            var rect = (RectTransform)button.transform;
            var position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center));
            var state = new MouseState { position = position };
            int before = _pointer;
            InputSystem.QueueStateEvent(_mouse, state);
            yield return null;
            InputSystem.QueueStateEvent(_mouse, state.WithButton(MouseButton.Left));
            yield return null;
            bool pressed = Mouse.current == _mouse && _mouse.leftButton.isPressed;
            InputSystem.QueueStateEvent(_mouse, new MouseState { position = position });
            yield return null;
            if (!pressed || _mouse.leftButton.isPressed || _pointer - before < 3)
                _failures.Add($"{label} 点击 {position} 事件 {before}->{_pointer}，按下={pressed}，释放={!_mouse.leftButton.isPressed}");
            yield return null;
        }

        public void Dispose()
        {
            InputSystem.onEvent -= Observe;
            InputSystem.RemoveDevice(_mouse);
            InputSystem.RemoveDevice(_keyboard);
        }
    }
}
