namespace EnviroWatch.Environmental.Api.Domain;

/// <summary>Lý do bỏ một message (design §2.3). Message bị bỏ được log rồi ack — không bao giờ retry.</summary>
public enum RejectionReason
{
    UnknownRegion,
    UnknownMetric,
    NonFiniteValue,
    MissingTimestamp,
    FutureTimestamp,
    InvalidSource,
    InvalidUnit,
}
