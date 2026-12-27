using System;
using System.Collections.Generic;
using NeonDistrict.Core.Models;

namespace NeonDistrict.Core.Events
{
    public sealed class DomainEventLog
    {
        private readonly List<DomainEvent> _events = new List<DomainEvent>();
        private long _lastSequenceNumber;

        public long LastSequenceNumber
        {
            get { return _lastSequenceNumber; }
        }

        public int Count
        {
            get { return _events.Count; }
        }

        public IReadOnlyList<DomainEvent> Events
        {
            get { return _events.AsReadOnly(); }
        }

        public DomainEvent Append(
            DomainEventType eventType,
            string aggregateId,
            string idempotencyKey = "",
            AccountType? fromAccount = null,
            AccountType? toAccount = null,
            TransactionPurpose purpose = TransactionPurpose.General,
            long amount = 0,
            long feeAmount = 0,
            int wantedLevel = 0,
            string channelId = "",
            string reason = "",
            Dictionary<string, string> metadata = null,
            string timestampUtc = null)
        {
            long nextSeq = _lastSequenceNumber + 1;
            var evt = new DomainEvent
            {
                SequenceNumber = nextSeq,
                EventId = "evt_" + nextSeq.ToString("D8"),
                EventType = eventType,
                TimestampUtc = string.IsNullOrEmpty(timestampUtc)
                    ? DateTime.UtcNow.ToString("O")
                    : timestampUtc,
                AggregateId = aggregateId ?? string.Empty,
                IdempotencyKey = idempotencyKey ?? string.Empty,
                FromAccount = fromAccount,
                ToAccount = toAccount,
                Purpose = purpose,
                Amount = amount,
                FeeAmount = feeAmount,
                WantedLevel = wantedLevel,
                ChannelId = channelId ?? string.Empty,
                Reason = reason ?? string.Empty,
                Metadata = metadata != null
                    ? new Dictionary<string, string>(metadata)
                    : new Dictionary<string, string>()
            };

            _events.Add(evt);
            _lastSequenceNumber = nextSeq;
            return evt;
        }

        public void LoadEvents(IEnumerable<DomainEvent> events)
        {
            if (events == null)
            {
                throw new ArgumentNullException("events");
            }

            var staged = new List<DomainEvent>();
            long expectedSeq = 1;
            foreach (DomainEvent evt in events)
            {
                if (evt == null)
                {
                    throw new InvalidOperationException("Domain event log cannot contain null entries.");
                }
                if (evt.SequenceNumber != expectedSeq)
                {
                    throw new InvalidOperationException(
                        string.Format("Non-monotonic event sequence: expected {0}, got {1}.", expectedSeq, evt.SequenceNumber));
                }

                staged.Add(evt);
                expectedSeq++;
            }

            _events.Clear();
            _events.AddRange(staged);
            _lastSequenceNumber = staged.Count > 0 ? staged[staged.Count - 1].SequenceNumber : 0;
        }

        public List<DomainEvent> GetEventsSince(long sequenceNumber)
        {
            var result = new List<DomainEvent>();
            for (int i = 0; i < _events.Count; i++)
            {
                if (_events[i].SequenceNumber > sequenceNumber)
                {
                    result.Add(_events[i]);
                }
            }
            return result;
        }

        public List<DomainEvent> GetEventsByType(DomainEventType eventType)
        {
            var result = new List<DomainEvent>();
            for (int i = 0; i < _events.Count; i++)
            {
                if (_events[i].EventType == eventType)
                {
                    result.Add(_events[i]);
                }
            }
            return result;
        }

        public bool VerifyMonotonicSequence()
        {
            long expected = 1;
            for (int i = 0; i < _events.Count; i++)
            {
                if (_events[i] == null || _events[i].SequenceNumber != expected)
                {
                    return false;
                }
                expected++;
            }
            return _lastSequenceNumber == (_events.Count > 0 ? _events[_events.Count - 1].SequenceNumber : 0);
        }

        public void Clear()
        {
            _events.Clear();
            _lastSequenceNumber = 0;
        }
    }
}
