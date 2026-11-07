using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace pingt
{

  internal enum enumRangeType : byte
  {
    Success = 0,
    Failed = 1
  }

  internal class clsPingRanges : IEnumerable<clsPingRange>
  {

    private List<clsPingRange> mobjPingRanges;

    private long mintTotalCount;

    public clsPingRanges(DateTime dtmStartTime)
    {
      mobjPingRanges = new List<clsPingRange>();
      mobjPingRanges.Add(new clsPingRange(dtmStartTime));

      mintTotalCount = 0;
    }

    public long TotalCount
    {
      get
      {
        return mintTotalCount;
      }
    }

    public void IncCount(enumRangeType intRangeType)
    {

      clsPingRange objCurrentPingRange = mobjPingRanges.Last();

      if (objCurrentPingRange.RangeType == null)
      {
        objCurrentPingRange.RangeType = intRangeType;
      }
      else if (objCurrentPingRange.RangeType != intRangeType)
      {

        objCurrentPingRange.EndDate = DateTime.UtcNow;

        objCurrentPingRange = new clsPingRange(objCurrentPingRange.EndDate.Value); // New Ping Range
        objCurrentPingRange.RangeType = intRangeType;

        mobjPingRanges.Add(objCurrentPingRange);

      }

      mintTotalCount += 1;
      objCurrentPingRange.IncCount();

    }

    public IEnumerator<clsPingRange> GetEnumerator()
    {
      return mobjPingRanges.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
      return mobjPingRanges.GetEnumerator();
    }

  }

  internal class clsPingRange
  {

    private enumRangeType? mintRangeType;
    private long mintCount;

    public clsPingRange(DateTime dtmStartDate)
    {
      StartDate = dtmStartDate;
    }

    public DateTime StartDate { get; }
    public DateTime? EndDate { get; set; }
    public enumRangeType? RangeType { get; set; }

    public long Count
    {
      get
      {
        return mintCount;
      }
    }

    public void IncCount()
    {
      mintCount += 1;
    }

  }
}
