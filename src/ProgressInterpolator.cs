using System;

namespace HapticMotionAuraLight
{
    /// <summary>
    /// Estimates live progress between bursty Steam ACF manifest updates using
    /// known work bytes and the current download rate (Mbps from content_log).
    /// </summary>
    public sealed class ProgressInterpolator
    {
        private long _checkpointDoneBytes;
        private long _estimatedDoneBytes;
        private long _workBytes;
        private double _bytesPerSec;

        public long CheckpointDoneBytes => _checkpointDoneBytes;
        public long EstimatedDoneBytes => _estimatedDoneBytes;

        public double? TickWithBytes(long acfDoneBytes, long workBytes, double deltaSeconds, bool extrapolate)
        {
            if (workBytes <= 0 || acfDoneBytes >= workBytes)
            {
                Reset();
                return null;
            }

            acfDoneBytes = Math.Clamp(acfDoneBytes, 0, workBytes - 1);

            if (_workBytes != workBytes)
            {
                _checkpointDoneBytes = Math.Min(_checkpointDoneBytes, workBytes - 1);
                _estimatedDoneBytes = Math.Min(_estimatedDoneBytes, workBytes - 1);
                _workBytes = workBytes;
            }

            if (acfDoneBytes > _checkpointDoneBytes)
            {
                _checkpointDoneBytes = acfDoneBytes;
            }

            if (_estimatedDoneBytes < _checkpointDoneBytes)
            {
                _estimatedDoneBytes = _checkpointDoneBytes;
            }

            if (acfDoneBytes > _estimatedDoneBytes)
            {
                _estimatedDoneBytes = acfDoneBytes;
            }

            if (extrapolate && _bytesPerSec > 0 && deltaSeconds > 0)
            {
                long advance = (long)(_bytesPerSec * deltaSeconds);
                if (advance > 0)
                {
                    _estimatedDoneBytes = Math.Min(_estimatedDoneBytes + advance, workBytes - 1);
                }
            }
            else
            {
                _estimatedDoneBytes = _checkpointDoneBytes;
            }

            _estimatedDoneBytes = Math.Clamp(_estimatedDoneBytes, 0, workBytes - 1);

            return (double)_estimatedDoneBytes / workBytes;
        }

        public void SetDownloadRateMbps(double mbps)
        {
            _bytesPerSec = mbps > 0 ? mbps * 1_000_000d / 8d : 0;
        }

        public void Reset()
        {
            _checkpointDoneBytes = 0;
            _estimatedDoneBytes = 0;
            _workBytes = 0;
            _bytesPerSec = 0;
        }
    }
}
