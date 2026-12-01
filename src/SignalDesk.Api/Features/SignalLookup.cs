using Microsoft.EntityFrameworkCore;
using SignalDesk.Api.Contracts;
using SignalDesk.Api.Data;

namespace SignalDesk.Api.Features;

public static class SignalLookup
{
    public static async Task<Signal?> FindAsync(DeskDb db, string id, CancellationToken ct)
    {
        var json = await db.Signals.AsNoTracking().Where(x => x.Id == id).Select(x => x.PayloadJson).FirstOrDefaultAsync(ct)
            ?? await db.SectorSignals.AsNoTracking().Where(x => x.Id == id).Select(x => x.PayloadJson).FirstOrDefaultAsync(ct);
        return json is null ? null : Wire.Decode<Signal>(json);
    }
}
