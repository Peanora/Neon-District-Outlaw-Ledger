using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using NeonDistrict.Core;
using NeonDistrict.Core.Contracts;
using NeonDistrict.Core.Persistence;
using UnityEngine;

namespace NeonDistrict.Tests.Experience
{
    internal sealed class V21SaveFixture
    {
        // The host pins the original capture record independently of the candidate and slot.
        private const string Manifest = "TestData/V21/manifest.json";
        private const string Original = "TestData/V21/slot.save.json";
        private const string Pin = "NEON_V21_MANIFEST_SHA256";
        private readonly byte[] _original;
        public GameSaveSnapshot Save { get; }

        private V21SaveFixture(byte[] original, GameSaveSnapshot save)
        {
            _original = original;
            Save = save;
        }

        [Serializable]
        private class Capture
        {
            public string version, sourceCommit, captureId, generation, sha256;
        }

        private static string Digest(byte[] bytes)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        public static V21SaveFixture Stage(string directory, string candidate, out string evidence)
        {
            string pin = Environment.GetEnvironmentVariable(Pin)?.Trim();
            evidence = $"缺少 V2.1 原档或采集凭据，需宿主提供 {Original}、{Manifest} 和独立校验值 {Pin}";
            if (string.IsNullOrEmpty(pin) || !File.Exists(Manifest) || !File.Exists(Original)) return null;

            var record = File.ReadAllBytes(Manifest);
            if (!Digest(record).Equals(pin, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("V2.1 采集记录与宿主校验值不符");
            var source = JsonUtility.FromJson<Capture>(Encoding.UTF8.GetString(record).TrimStart('\uFEFF'));
            if (source?.version != "V2.1" || source.sourceCommit?.Length != 40 || !source.sourceCommit.All(Uri.IsHexDigit) ||
                source.sourceCommit.Equals(candidate, StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(source.captureId) || string.IsNullOrWhiteSpace(source.generation))
                throw new InvalidDataException("V2.1 采集记录缺少独立来源版本、提交、采集编号或生成依据");

            var bytes = File.ReadAllBytes(Original);
            string digest = Digest(bytes);
            if (!digest.Equals(source.sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("原档字节与 V2.1 采集记录 SHA-256 不符");
            var parsed = SaveSlotEnvelope.TryParseAndVerify(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
            if (!parsed.Ok) throw new InvalidDataException("V2.1 原档校验失败 " + parsed.ErrorMessage);
            var save = parsed.Snapshot;
            int slot = parsed.Envelope.SlotIndex;
            if (slot < 1 || slot > 3 || save.SlotIndex != slot || save.Vehicles.Count == 0 ||
                (save.ContractHistory.Count == 0 && save.ActiveContract == null) || save.Player.Health <= 0 ||
                !save.Player.Weapons.Any(w => w.SlotIndex == save.Player.ActiveWeaponSlot && w.MagazineAmmo > 0))
                throw new InvalidDataException("需要菜单槽位 1–3、有车辆和合约记录、角色存活且当前武器有弹药的 V2.1 原档");

            Directory.CreateDirectory(directory);
            File.WriteAllBytes(new AtomicSaveSlotStore(directory).GetPrimaryPath(slot), bytes);
            evidence = $"{source.version} commit={source.sourceCommit} capture={source.captureId} 生成={source.generation} " +
                $"manifestSHA256={pin} slot={slot} SHA256={digest}";
            return new V21SaveFixture(bytes, save);
        }

        public bool MatchesOriginal(string path) =>
            File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(_original);

        private static bool Matches(ActiveContractState actual, ContractSaveState saved) =>
            actual == null || saved == null ? actual == null && saved == null :
            actual.RunId == saved.RunId && actual.ContractId == saved.ContractId && actual.Stage == saved.Stage &&
            actual.Approach == saved.Approach && actual.InvolvedVehicleId == saved.InvolvedVehicleId &&
            actual.GarageHeistStage == saved.GarageHeistStage && actual.LockedDeposit == saved.LockedDeposit &&
            actual.DepositAccount == saved.DepositAccount && actual.EscrowSettled == saved.EscrowSettled &&
            actual.DepositForfeited == saved.DepositForfeited && actual.DepositRefunded == saved.DepositRefunded &&
            actual.RewardClaimed == saved.RewardClaimed && actual.DirtyRewardPaid == saved.DirtyRewardPaid &&
            actual.CleanRewardPaid == saved.CleanRewardPaid;

        public void Check(GameDomainSession game, int shots, string phase, List<string> failures)
        {
            var save = Save;
            var ledger = game.Ledger;
            var accounts = save.Accounts;
            if (game.LastLoadStatus != SaveLoadStatus.LoadedPrimary || game.ActiveSaveSlot != save.SlotIndex)
                failures.Add($"{phase} 读档={game.LastLoadStatus} 槽位={game.ActiveSaveSlot}");
            if (ledger.Bank != accounts.Bank || ledger.Cash != accounts.Cash ||
                ledger.Dirty != accounts.Dirty || ledger.Escrow != accounts.Escrow)
                failures.Add($"{phase} 银行/现金/黑钱/托管={ledger.Bank}/{ledger.Cash}/{ledger.Dirty}/{ledger.Escrow}");
            if (game.Vehicles.GetAllOwnedVehicles().Count != save.Vehicles.Count || !save.Vehicles.All(v =>
                game.Vehicles.TryGetVehicle(v.VehicleId, out var car) && car.State == v.State &&
                car.Durability == v.Durability && car.MaxDurability == v.MaxDurability))
                failures.Add($"{phase} 车辆所有权、状态或耐久与原档不符");
            var player = save.Player;
            var combat = game.Combat;
            var weapons = combat.Weapons;
            if (combat.Health != player.Health || combat.Armor != player.Armor || combat.ActiveSlot != player.ActiveWeaponSlot ||
                weapons.Count != player.Weapons.Count || !player.Weapons.All(w => weapons.Any(a =>
                    a.SlotIndex == w.SlotIndex && a.WeaponId == w.WeaponId && a.ReserveAmmo == w.ReserveAmmo &&
                    a.MagazineAmmo == w.MagazineAmmo - (w.SlotIndex == player.ActiveWeaponSlot ? shots : 0))))
                failures.Add($"{phase} 生命/护甲={combat.Health}/{combat.Armor} 武器={combat.ActiveWeapon?.WeaponId} " +
                    $"余弹={combat.ActiveWeapon?.MagazineAmmo} 预期消耗={shots}");
            var history = game.Contracts.History;
            if (!Matches(game.Contracts.ActiveContract, save.ActiveContract) || history.Count != save.ContractHistory.Count ||
                !history.Select((run, i) => Matches(run, save.ContractHistory[i])).All(match => match))
                failures.Add($"{phase} 合约={game.Contracts.ActiveContract?.RunId} 历史={history.Count} 阶段或结算与原档不符");
        }
    }
}
