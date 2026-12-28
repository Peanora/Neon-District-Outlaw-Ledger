using NeonDistrict.Core.Combat;
using NeonDistrict.Gameplay.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace NeonDistrict.UI.Core
{
    // Session-local progress. Opening a menu or waiting never completes a step.
    internal sealed class GameplayOnboarding
    {
        private Vector3 _initialView;
        private bool _moveRequested, _lookRequested;
        private bool _moved, _looked, _entered, _accelerated, _stopped;
        private bool _aimed, _fired;

        public bool NeedsVehicleGuide => !_entered;

        public void RecordShot() => _fired = true;

        public GameplayHintState Driving(float speedKph, bool nitroAvailable, bool inputEnabled)
        {
            if (inputEnabled)
            {
                _entered = true;
                _initialView = Vector3.zero;
                _moveRequested = _lookRequested = false;
                _accelerated |= speedKph > 5f;
                _stopped |= _accelerated && speedKph < 1f;
            }
            if (_stopped) return GameplayHintState.Compose(true, false, false, speedKph, null, null);
            string controls = _accelerated ? "驾驶 · S 制动 / 倒车   A D 转向" :
                "驾驶 · W 加速   S 制动 / 倒车   A D 转向";
            return GameplayHintState.Compose(true, false, false, speedKph, controls,
                nitroAvailable ? "空格 手刹   W + Shift 氮气" : "空格 手刹");
        }

        private void ObserveOnFoot(ThirdPersonPlayerRig player, bool inputEnabled)
        {
            // FixedUpdate consumes the movement sampled in the previous Update.
            if (!_moved)
            {
                _moved = inputEnabled && _moveRequested && player.CurrentSpeed > 0.5f;
                var keys = Keyboard.current;
                _moveRequested = inputEnabled && keys != null &&
                    (keys.wKey.isPressed || keys.sKey.isPressed || keys.aKey.isPressed || keys.dKey.isPressed ||
                     keys.upArrowKey.isPressed || keys.downArrowKey.isPressed ||
                     keys.leftArrowKey.isPressed || keys.rightArrowKey.isPressed);
            }
            if (!_looked && player.FollowCamera)
            {
                // Ignore passive camera settling, but allow a short mouse gesture to
                // finish rotating the smoothed camera after the delta returns to zero.
                var forward = player.FollowCamera.transform.forward;
                _lookRequested = inputEnabled && (_lookRequested ||
                    (Mouse.current != null && Mouse.current.delta.ReadValue().sqrMagnitude > 0f));
                if (!_lookRequested || _initialView == Vector3.zero) _initialView = forward;
                _looked = _lookRequested && Vector3.Angle(_initialView, forward) > 5f;
            }
        }

        public GameplayHintState OnFoot(ThirdPersonPlayerRig player, bool inputEnabled, bool canEnter, string vehicleGuide,
            WeaponSlotState weapon, bool aiming, bool reloading)
        {
            ObserveOnFoot(player, inputEnabled);
            string combat = CombatHint(weapon, aiming, reloading);
            if (aiming)
                return GameplayHintState.Compose(false, canEnter, true, 0f, "瞄准中", combat);

            string title = "";
            if (!_moved) title = _looked ? "徒步 · WASD 移动" : "徒步 · WASD 移动   鼠标 环视";
            else if (!_looked) title = "徒步 · 鼠标 环视";
            else if (!string.IsNullOrEmpty(vehicleGuide)) title = "徒步 · 寻找车辆";

            string body = vehicleGuide;
            if (!_moved && !player.IsCrouching) body += "\nShift 冲刺   C 蹲伏   空格 跳跃";
            if (combat.Length > 0) body += "\n" + combat;
            return GameplayHintState.Compose(false, canEnter, false, 0f, title, body);
        }

        private string CombatHint(WeaponSlotState weapon, bool aiming, bool reloading)
        {
            if (weapon == null || reloading) return "";
            if (weapon.IsMelee) return "左键 近战攻击";
            _aimed |= aiming;
            if (weapon.MagazineAmmo == 0)
                return weapon.ReserveAmmo > 0 ? "R 换弹" : "弹药耗尽";
            if (aiming) return "左键 射击";
            if (_aimed) return _fired ? "" : "左键 射击";
            return _fired ? "右键 瞄准" : "右键 瞄准   左键 射击";
        }
    }
}
