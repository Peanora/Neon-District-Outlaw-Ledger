using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace NeonDistrict.Core.Persistence
{
    public enum SaveLoadStatus
    {
        LoadedPrimary = 0,
        RolledBackToBackup = 1,
        CorruptedNoBackup = 2,
        NotFound = 3
    }

    public sealed class SaveSlotWriteResult
    {
        public bool Ok { get; set; }
        public int SlotIndex { get; set; }
        public string PrimaryPath { get; set; }
        public string BackupPath { get; set; }
        public string Sha256 { get; set; }
        public bool RotatedBackup { get; set; }
        public string ErrorMessage { get; set; }
    }

    public sealed class SaveSlotLoadResult
    {
        public SaveLoadStatus Status { get; set; }
        public int SlotIndex { get; set; }
        public GameSaveSnapshot Snapshot { get; set; }
        public SaveSlotEnvelope Envelope { get; set; }
        public int MigratedFromVersion { get; set; }
        public string SourcePath { get; set; }
        public string PrimaryError { get; set; }
        public string BackupError { get; set; }

        public bool LoadedSuccessfully
        {
            get
            {
                return (Status == SaveLoadStatus.LoadedPrimary || Status == SaveLoadStatus.RolledBackToBackup)
                    && Snapshot != null;
            }
        }
    }

    public sealed class SaveSlotHealthReport
    {
        public int SlotIndex { get; set; }
        public bool PrimaryExists { get; set; }
        public bool PrimaryHealthy { get; set; }
        public bool BackupExists { get; set; }
        public bool BackupHealthy { get; set; }
        public string SavedAtUtc { get; set; }
        public string Label { get; set; }
        public string DiagnosticMessage { get; set; }

        public bool IsRecoverable
        {
            get { return PrimaryHealthy || BackupHealthy; }
        }
    }

    public sealed class AtomicSaveSlotStore
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public string RootDirectory { get; private set; }
        public int MaxSlots { get; private set; }

        public AtomicSaveSlotStore(string rootDirectory, int maxSlots = 10)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("Save root directory cannot be empty.", "rootDirectory");
            }
            if (maxSlots <= 0)
            {
                throw new ArgumentOutOfRangeException("maxSlots", "MaxSlots must be > 0.");
            }

            RootDirectory = rootDirectory;
            MaxSlots = maxSlots;
        }

        public string GetPrimaryPath(int slotIndex)
        {
            ValidateSlotIndex(slotIndex);
            return Path.Combine(RootDirectory, string.Format("slot_{0:D2}.save.json", slotIndex));
        }

        public string GetTempPath(int slotIndex)
        {
            ValidateSlotIndex(slotIndex);
            return Path.Combine(RootDirectory, string.Format("slot_{0:D2}.save.json.tmp", slotIndex));
        }

        public string GetBackupPath(int slotIndex)
        {
            ValidateSlotIndex(slotIndex);
            return Path.Combine(RootDirectory, string.Format("slot_{0:D2}.save.json.bak", slotIndex));
        }

        public SaveSlotWriteResult SaveSlot(int slotIndex, GameSaveSnapshot snapshot)
        {
            ValidateSlotIndex(slotIndex);
            if (snapshot == null)
            {
                return new SaveSlotWriteResult
                {
                    Ok = false,
                    SlotIndex = slotIndex,
                    ErrorMessage = "Snapshot cannot be null."
                };
            }

            string primaryPath = GetPrimaryPath(slotIndex);
            string tmpPath = GetTempPath(slotIndex);
            string backupPath = GetBackupPath(slotIndex);

            try
            {
                Directory.CreateDirectory(RootDirectory);

                SaveSlotEnvelope envelope = SaveSlotEnvelope.Create(slotIndex, snapshot);
                string json = envelope.ToJson();

                // 1) Write fully to .tmp and flush
                using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(fs, Utf8NoBom))
                {
                    writer.Write(json);
                    writer.Flush();
                    fs.Flush(true);
                }

                // 2) Read back .tmp and verify SHA-256 + full deserialization integrity
                string verifyText = File.ReadAllText(tmpPath, Utf8NoBom);
                SaveEnvelopeParseResult verifyRes = SaveSlotEnvelope.TryParseAndVerify(verifyText, slotIndex);
                if (!verifyRes.Ok)
                {
                    SafeDelete(tmpPath);
                    return new SaveSlotWriteResult
                    {
                        Ok = false,
                        SlotIndex = slotIndex,
                        PrimaryPath = primaryPath,
                        BackupPath = backupPath,
                        ErrorMessage = "Temp save verification failed: " + verifyRes.ErrorMessage
                    };
                }

                // 3) Rotate previous healthy primary to .bak and atomically replace primary
                bool rotatedBackup = false;
                if (File.Exists(primaryPath))
                {
                    bool primaryIsHealthy = IsFileHealthy(primaryPath, slotIndex);
                    if (primaryIsHealthy)
                    {
                        File.Replace(tmpPath, primaryPath, backupPath, true);
                        rotatedBackup = true;
                    }
                    else
                    {
                        // Do not overwrite a potentially healthy .bak with a corrupted primary
                        File.Delete(primaryPath);
                        File.Move(tmpPath, primaryPath);
                    }
                }
                else
                {
                    File.Move(tmpPath, primaryPath);
                }

                return new SaveSlotWriteResult
                {
                    Ok = true,
                    SlotIndex = slotIndex,
                    PrimaryPath = primaryPath,
                    BackupPath = backupPath,
                    Sha256 = envelope.Sha256,
                    RotatedBackup = rotatedBackup,
                    ErrorMessage = string.Empty
                };
            }
            catch (Exception ex)
            {
                SafeDelete(tmpPath);
                return new SaveSlotWriteResult
                {
                    Ok = false,
                    SlotIndex = slotIndex,
                    PrimaryPath = primaryPath,
                    BackupPath = backupPath,
                    ErrorMessage = ex.Message
                };
            }
        }

        public SaveSlotLoadResult LoadSlot(int slotIndex)
        {
            ValidateSlotIndex(slotIndex);
            string primaryPath = GetPrimaryPath(slotIndex);
            string backupPath = GetBackupPath(slotIndex);

            bool primaryExists = File.Exists(primaryPath);
            bool backupExists = File.Exists(backupPath);

            if (!primaryExists && !backupExists)
            {
                return new SaveSlotLoadResult
                {
                    Status = SaveLoadStatus.NotFound,
                    SlotIndex = slotIndex,
                    SourcePath = string.Empty,
                    PrimaryError = string.Empty,
                    BackupError = string.Empty
                };
            }

            string primaryError = string.Empty;
            if (primaryExists)
            {
                SaveEnvelopeParseResult primaryRes = ReadAndVerifyFile(primaryPath, slotIndex);
                if (primaryRes.Ok)
                {
                    return new SaveSlotLoadResult
                    {
                        Status = SaveLoadStatus.LoadedPrimary,
                        SlotIndex = slotIndex,
                        Snapshot = primaryRes.Snapshot,
                        Envelope = primaryRes.Envelope,
                        MigratedFromVersion = primaryRes.MigratedFromVersion,
                        SourcePath = primaryPath,
                        PrimaryError = string.Empty,
                        BackupError = string.Empty
                    };
                }
                primaryError = primaryRes.ErrorMessage;
            }
            else
            {
                primaryError = "Primary save file missing.";
            }

            string backupError = string.Empty;
            if (backupExists)
            {
                SaveEnvelopeParseResult backupRes = ReadAndVerifyFile(backupPath, slotIndex);
                if (backupRes.Ok)
                {
                    return new SaveSlotLoadResult
                    {
                        Status = SaveLoadStatus.RolledBackToBackup,
                        SlotIndex = slotIndex,
                        Snapshot = backupRes.Snapshot,
                        Envelope = backupRes.Envelope,
                        MigratedFromVersion = backupRes.MigratedFromVersion,
                        SourcePath = backupPath,
                        PrimaryError = primaryError,
                        BackupError = string.Empty
                    };
                }
                backupError = backupRes.ErrorMessage;
            }
            else
            {
                backupError = "No backup file available.";
            }

            return new SaveSlotLoadResult
            {
                Status = SaveLoadStatus.CorruptedNoBackup,
                SlotIndex = slotIndex,
                Snapshot = null,
                Envelope = null,
                MigratedFromVersion = 0,
                SourcePath = string.Empty,
                PrimaryError = primaryError,
                BackupError = backupError
            };
        }

        public SaveSlotHealthReport InspectSlotHealth(int slotIndex)
        {
            ValidateSlotIndex(slotIndex);
            string primaryPath = GetPrimaryPath(slotIndex);
            string backupPath = GetBackupPath(slotIndex);

            bool primaryExists = File.Exists(primaryPath);
            bool backupExists = File.Exists(backupPath);
            SaveEnvelopeParseResult primaryRes = primaryExists ? ReadAndVerifyFile(primaryPath, slotIndex) : null;
            SaveEnvelopeParseResult backupRes = backupExists ? ReadAndVerifyFile(backupPath, slotIndex) : null;

            bool primaryHealthy = primaryRes != null && primaryRes.Ok;
            bool backupHealthy = backupRes != null && backupRes.Ok;

            GameSaveSnapshot best = primaryHealthy ? primaryRes.Snapshot : (backupHealthy ? backupRes.Snapshot : null);
            string diag;
            if (!primaryExists && !backupExists)
            {
                diag = "Empty";
            }
            else if (primaryHealthy)
            {
                diag = backupHealthy ? "Healthy (Primary + Backup)" : "Healthy (Primary)";
            }
            else if (backupHealthy)
            {
                diag = "Primary corrupted; healthy backup available (" + (primaryRes != null ? primaryRes.ErrorMessage : "missing") + ")";
            }
            else
            {
                diag = "Corrupted with no healthy backup";
            }

            return new SaveSlotHealthReport
            {
                SlotIndex = slotIndex,
                PrimaryExists = primaryExists,
                PrimaryHealthy = primaryHealthy,
                BackupExists = backupExists,
                BackupHealthy = backupHealthy,
                SavedAtUtc = best != null ? best.SavedAtUtc : string.Empty,
                Label = best != null ? best.Label : string.Empty,
                DiagnosticMessage = diag
            };
        }

        public List<SaveSlotHealthReport> InspectExistingSlots()
        {
            var reports = new List<SaveSlotHealthReport>();
            for (int i = 0; i < MaxSlots; i++)
            {
                SaveSlotHealthReport report = InspectSlotHealth(i);
                if (report.PrimaryExists || report.BackupExists)
                {
                    reports.Add(report);
                }
            }
            return reports;
        }

        public void DeleteSlot(int slotIndex)
        {
            ValidateSlotIndex(slotIndex);
            SafeDelete(GetPrimaryPath(slotIndex));
            SafeDelete(GetTempPath(slotIndex));
            SafeDelete(GetBackupPath(slotIndex));
        }

        private bool IsFileHealthy(string path, int slotIndex)
        {
            return ReadAndVerifyFile(path, slotIndex).Ok;
        }

        private static SaveEnvelopeParseResult ReadAndVerifyFile(string path, int slotIndex)
        {
            try
            {
                string text = File.ReadAllText(path, Utf8NoBom);
                return SaveSlotEnvelope.TryParseAndVerify(text, slotIndex);
            }
            catch (Exception ex)
            {
                return new SaveEnvelopeParseResult
                {
                    Ok = false,
                    ErrorMessage = "Failed reading save file: " + ex.Message
                };
            }
        }

        private void ValidateSlotIndex(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= MaxSlots)
            {
                throw new ArgumentOutOfRangeException("slotIndex",
                    string.Format("SlotIndex must be in [0, {0}), got {1}.", MaxSlots, slotIndex));
            }
        }

        private static void SafeDelete(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
                // Best-effort cleanup
            }
        }
    }
}
