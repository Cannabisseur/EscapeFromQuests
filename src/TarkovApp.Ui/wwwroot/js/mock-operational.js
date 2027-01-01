// The mock's answer for the operational tab: invented completions of daily and weekly tasks, with
// traders of the mock quests. The PvP character has done none.

const AGO_HOURS = [2, 3, 27, 49, 50, 98, 170, 190, 300, 410, 505, 640];

export function createMockOperational({ scenario, taint, mode, rows, now }) {
  return {
    'operational.get': () => {
      const traders = [];
      for (const { trader } of rows()) {
        if (trader.imageUrl && !traders.some(t => t.id === trader.id)) traders.push(trader);
        if (traders.length === 5) break;
      }
      const empty = scenario === 'empty' || mode() !== 'pve' || !traders.length;
      const named = trader => ({ ...trader, name: taint(trader.name) });
      const done = empty ? [] : AGO_HOURS.map((hours, index) => ({
        trader: traders[(index * index) % traders.length],
        at: new Date(now() - hours * 3600_000).toISOString(),
      }));
      const weekAgo = new Date(now() - 7 * 86400_000).toISOString();
      return {
        resetAt: empty ? null : new Date(now() - 40 * 86400_000).toISOString(),
        total: done.length,
        traders: traders.map(trader => {
          const theirs = done.filter(completion => completion.trader === trader);
          return {
            trader: named(trader),
            total: theirs.length,
            lastWeek: theirs.filter(completion => completion.at >= weekAgo).length,
            lastAt: theirs[0]?.at ?? null,
          };
        }).filter(t => t.total).sort((a, b) => b.lastAt.localeCompare(a.lastAt)),
        recent: done.map(completion => ({ trader: named(completion.trader), at: completion.at })),
      };
    },
  };
}
