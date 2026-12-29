import SwiftUI

struct PopoverView: View {
    @ObservedObject var model: UsageModel
    private static let english = Locale(identifier: "en_US")
    private static let shownModels = 4

    var body: some View {
        VStack(alignment: .leading, spacing: 18) {
            header
            periods
            limits
            section("By model", rows: modelRows)
            section("By type", rows: typeRows)
            Divider()
            footer
        }
        .padding(18)
        .frame(width: 340)
        .environment(\.locale, Self.english)
    }

    // MARK: - Headline

    private var header: some View {
        let total = model.total(model.period)
        return VStack(alignment: .leading, spacing: 2) {
            Text(title)
                .foregroundStyle(.secondary)
            Text(short(total))
                .font(.system(size: 40, weight: .semibold))
            Text("\(full(total)) tokens")
                .foregroundStyle(.secondary)
                .monospacedDigit()
                .textSelection(.enabled)
        }
    }

    private var title: String {
        switch model.period {
        case .today: return "Used today"
        case .week: return "Used in the last 7 days"
        case .month: return "Used this month"
        case .all:
            guard let oldest = model.snapshot.oldest else { return "Used in total" }
            return "Used since \(oldest.formatted(.dateTime.month(.abbreviated).day().locale(Self.english)))"
        }
    }

    // MARK: - Period (the chosen one also shows in the menu bar)

    private var periods: some View {
        HStack(spacing: 6) {
            ForEach(Period.allCases) { p in
                let selected = p == model.period
                Button { model.period = p } label: {
                    VStack(spacing: 2) {
                        Text(p.label)
                            .font(.caption)
                            .foregroundStyle(selected ? .primary : .secondary)
                        Text(short(model.total(p)))
                            .fontWeight(selected ? .semibold : .regular)
                            .monospacedDigit()
                            .lineLimit(1)
                            .minimumScaleFactor(0.8)
                    }
                    .frame(maxWidth: .infinity)
                    .padding(.vertical, 7)
                    .background(
                        RoundedRectangle(cornerRadius: 8)
                            .fill(selected ? Color.accentColor.opacity(0.2) : Color.primary.opacity(0.05)))
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityAddTraits(selected ? .isSelected : [])
                .help("Show \(p.label.lowercased()) in the menu bar")
            }
        }
    }

    // MARK: - Limit resets

    @ViewBuilder private var limits: some View {
        if !model.limits.isEmpty {
            VStack(alignment: .leading, spacing: 9) {
                Text("Limit resets").font(.headline)
                ForEach(Array(model.limits.enumerated()), id: \.offset) { _, limit in
                    HStack(alignment: .firstTextBaseline) {
                        VStack(alignment: .leading, spacing: 1) {
                            Text("\(limit.source == .claude ? "Claude" : "Codex") \(limit.name)")
                            if let used = limit.usedPercent {
                                Text("\(Int(used.rounded()))% used").font(.caption).foregroundStyle(.secondary)
                            } else if limit.estimated {
                                Text("Estimated").font(.caption).foregroundStyle(.secondary)
                            }
                        }
                        Spacer()
                        VStack(alignment: .trailing, spacing: 1) {
                            if let resets = limit.resets {
                                Text(clock(resets))
                                Text("in \(remaining(until: resets))").font(.caption).foregroundStyle(.secondary)
                            } else {
                                Text("Available now").foregroundStyle(.secondary)
                            }
                        }
                    }
                    .monospacedDigit()
                    .accessibilityElement(children: .combine)
                    .help(help(for: limit))
                }
            }
        }
    }

    private var now: Date { model.updated ?? Date() }

    private func clock(_ date: Date) -> String {
        let time = date.formatted(.dateTime.hour().minute().locale(Self.english))
        if Calendar.current.isDate(date, inSameDayAs: now) { return time }
        if let tomorrow = Calendar.current.date(byAdding: .day, value: 1, to: now),
           Calendar.current.isDate(date, inSameDayAs: tomorrow) { return "Tomorrow, " + time }
        return date.formatted(.dateTime.weekday(.abbreviated).month(.abbreviated).day().locale(Self.english)) + ", " + time
    }

    private func remaining(until date: Date) -> String {
        let minutes = max(1, Int((date.timeIntervalSince(now) / 60).rounded(.up)))
        if minutes >= 1440 { return "\(minutes / 1440)d \(minutes % 1440 / 60)h" }
        return minutes >= 60 ? "\(minutes / 60)h \(minutes % 60)m" : "\(minutes)m"
    }

    private func help(for limit: Limit) -> String {
        if limit.resets == nil { return "A new window starts with your next message." }
        if limit.source == .codex { return "Reported by Codex with its last response." }
        if !limit.estimated { return "Reported by Claude when the limit was reached." }
        return limit.name == "weekly"
            ? "Worked out from the last weekly reset Claude reported."
            : "Worked out from your first message on this computer. It can be off if you also use Claude elsewhere."
    }

    // MARK: - Lists with bars

    private struct Row: Identifiable {
        let name: String
        let count: Int
        var help = ""
        var counted = true
        var id: String { name }
    }

    private var modelRows: [Row] {
        let all = model.models(model.period).map { Row(name: $0.name, count: $0.count, help: "\(full($0.count)) tokens") }
        guard all.count > Self.shownModels + 1 else { return all }
        let rest = all.dropFirst(Self.shownModels)
        return all.prefix(Self.shownModels) + [Row(
            name: "\(rest.count) others",
            count: rest.reduce(0) { $0 + $1.count },
            help: rest.map { "\($0.name): \(short($0.count))" }.joined(separator: "\n"))]
    }

    private var typeRows: [Row] {
        let t = model.tally(model.period)
        return [
            Row(name: "Cache read", count: t.cacheRead,
                help: "Earlier conversation re-read from cache: \(full(t.cacheRead))", counted: model.includeCacheRead),
            Row(name: "Cache write", count: t.cacheWrite, help: "Conversation saved to cache: \(full(t.cacheWrite))"),
            Row(name: "Output", count: t.output, help: "Written by the model: \(full(t.output))"),
            Row(name: "Input", count: t.input, help: "New text sent to the model: \(full(t.input))"),
        ]
    }

    @ViewBuilder private func section(_ title: String, rows: [Row]) -> some View {
        let total = max(1, model.total(model.period))
        if !rows.isEmpty {
            VStack(alignment: .leading, spacing: 9) {
                Text(title).font(.headline)
                ForEach(rows) { row in
                    let share = row.counted ? Double(row.count) / Double(total) : 0
                    VStack(spacing: 4) {
                        HStack(spacing: 0) {
                            Text(row.name)
                            Spacer()
                            Text(short(row.count))
                            Text(row.counted ? percent(share) : "not counted")
                                .foregroundStyle(.secondary)
                                .frame(minWidth: 48, alignment: .trailing)
                        }
                        .monospacedDigit()
                        bar(share)
                    }
                    .opacity(row.counted ? 1 : 0.55)
                    .contentShape(Rectangle())
                    .help(row.help)
                    .accessibilityElement(children: .combine)
                }
            }
        }
    }

    private func bar(_ share: Double) -> some View {
        GeometryReader { area in
            ZStack(alignment: .leading) {
                Capsule().fill(Color.primary.opacity(0.08))
                Capsule().fill(Color.accentColor)
                    .frame(width: share > 0 ? max(4, area.size.width * min(1, share)) : 0)
            }
        }
        .frame(height: 4)
        .accessibilityHidden(true)
    }

    // MARK: - Footer

    private var footer: some View {
        HStack {
            status
                .font(.caption)
                .foregroundStyle(.secondary)
            Spacer()
            Menu("Settings") {
                Picker("Menu bar number", selection: $model.style) {
                    ForEach(NumberStyle.allCases) { Text($0.label).tag($0) }
                }
                Toggle("Count cache reads", isOn: $model.includeCacheRead)
                Toggle("Count Codex", isOn: $model.includeCodex)
                Divider()
                Toggle("Open at login", isOn: Binding(
                    get: { model.launchAtLogin }, set: { model.setLaunchAtLogin($0) }))
                Divider()
                Button("Quit TokenBar") { NSApp.terminate(nil) }
            }
            .menuStyle(.borderlessButton)
            .fixedSize()
        }
    }

    @ViewBuilder private var status: some View {
        if let problem = model.problem {
            Text(problem).foregroundStyle(.red).lineLimit(3)
        } else if let progress = model.progress {
            Text("Reading history \(Int(progress * 100))%").monospacedDigit()
        } else if let updated = model.updated {
            Text("Updated \(updated.formatted(.dateTime.hour().minute().locale(Self.english)))")
        } else {
            Text("Reading history")
        }
    }

    private func short(_ n: Int) -> String { NumberStyle.short.format(n) }
    private func full(_ n: Int) -> String { NumberStyle.full.format(n) }

    private func percent(_ share: Double) -> String {
        if share > 0, share < 0.01 { return "<1%" }
        return "\(Int((share * 100).rounded()))%"
    }
}
