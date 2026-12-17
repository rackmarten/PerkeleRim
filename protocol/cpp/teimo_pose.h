// Teimo's moves on Skyrim's side (TeimoPose, msc/src/Game/TeimoMoves.cs): MSC sends where his bones stand about 30 times
// a second, and Skyrim draws every frame in between, blending from where he was shown to the latest pose; on top, his
// head and neck turn to look at Kumpo. Header-only and free of Skyrim types, so the protocol tests cover it; Skyrim's
// half is skse/src/teimo/Teimo.cpp.

#pragma once

#include "../perkelerim_protocol.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>

namespace PerkeleRim::Teimo
{
    using Protocol::TeimoBone;
    using Protocol::TeimoPose;

    // A bone a_t of the way from a_a to a_b: its place along the line, its rotation along the shorter arc.
    inline TeimoBone Blend(const TeimoBone& a_a, const TeimoBone& a_b, float a_t)
    {
        const float t = std::clamp(a_t, 0.0f, 1.0f);
        TeimoBone   out{};
        for (int i = 0; i < 3; i++) {
            out.translation[i] = a_a.translation[i] + (a_b.translation[i] - a_a.translation[i]) * t;
        }
        float dot = 0.0f;
        for (int i = 0; i < 4; i++) {
            dot += a_a.rotation[i] * a_b.rotation[i];
        }
        const float sign = dot < 0.0f ? -1.0f : 1.0f;  // q and -q are the same turn: take the nearer
        dot *= sign;
        float wa = 1.0f - t, wb = t * sign;
        if (dot < 0.9995f) {
            const float angle = std::acos(dot);
            const float s = std::sin(angle);
            wa = std::sin((1.0f - t) * angle) / s;
            wb = std::sin(t * angle) / s * sign;
        }
        float length = 0.0f;
        for (int i = 0; i < 4; i++) {
            out.rotation[i] = a_a.rotation[i] * wa + a_b.rotation[i] * wb;
            length += out.rotation[i] * out.rotation[i];
        }
        length = std::sqrt(length);
        if (length > 0.0f) {
            for (auto& r : out.rotation) {
                r /= length;
            }
        }
        return out;
    }

    inline constexpr float kBlendShortest = 1.0f / 120.0f;  // seconds a blend takes at least
    inline constexpr float kBlendLongest = 0.1f;            // and at most, as after a pause (his stance kept once a second)
    inline constexpr float kPaceStart = 1.0f / 30.0f;       // MSC's pace before any gaps were seen (TeimoMoves.SendEvery)
    inline constexpr float kPaceWeight = 0.25f;             // of each new gap in the pace: poses come unevenly, a frame apart or two in one

    // The pose drawn between MSC's last two: each new pose blends from where he is shown at that moment over MSC's pace
    // (the gaps between its poses, smoothed), so he moves smoothly at any frame rate, a pose behind MSC at most.
    class PoseBlend
    {
    public:
        void Reset()
        {
            _count = 0;
            _any = false;
            _pace = kPaceStart;
        }

        // A pose arrived at a_now (seconds, any clock that runs with the frames).
        void Arrive(const TeimoPose& a_pose, double a_now)
        {
            const std::uint32_t count = (std::min)(a_pose.count, Protocol::kTeimoBoneMax);
            if (!_any || count != _count || a_now < _last) {
                for (std::uint32_t i = 0; i < count; i++) {
                    _from[i] = _to[i] = a_pose.bones[i];
                }
                _count = count;
                _any = true;
                _start = _last = a_now;
                _length = 0.0f;
                return;
            }
            for (std::uint32_t i = 0; i < count; i++) {
                _from[i] = At(i, a_now);
                _to[i] = a_pose.bones[i];
            }
            const float gap = static_cast<float>(a_now - _last);
            if (gap > 0.0f && gap < kBlendLongest) {
                _pace += (gap - _pace) * kPaceWeight;
            }
            _length = gap < kBlendLongest ? std::clamp(_pace, kBlendShortest, kBlendLongest) : kBlendLongest;
            _start = _last = a_now;
        }

        bool          Any() const { return _any; }
        std::uint32_t Count() const { return _count; }

        // How far from the pose shown when the latest arrived to the latest: 1 once there.
        float Progress(double a_now) const
        {
            return _length <= 0.0f ? 1.0f : std::clamp(static_cast<float>((a_now - _start) / _length), 0.0f, 1.0f);
        }

        TeimoBone At(std::uint32_t a_bone, double a_now) const { return Blend(_from[a_bone], _to[a_bone], Progress(a_now)); }

    private:
        std::array<TeimoBone, Protocol::kTeimoBoneMax> _from{};
        std::array<TeimoBone, Protocol::kTeimoBoneMax> _to{};
        std::uint32_t                                  _count = 0;
        bool                                           _any = false;
        double                                         _start = 0.0;
        double                                         _last = 0.0;
        float                                          _length = 0.0f;
        float                                          _pace = kPaceStart;
    };

    // His look: his head turned from the way his body faces, yaw clockwise seen from above (as headings), pitch up.
    struct Look
    {
        float yaw = 0.0f;
        float pitch = 0.0f;
    };

    inline constexpr float kLookYawMax = 1.22f;     // 70 degrees either side
    inline constexpr float kLookUpMax = 0.35f;      // 20 degrees up
    inline constexpr float kLookDownMax = 0.52f;    // 30 degrees down
    inline constexpr float kLookBehind = 2.1f;      // past 120 degrees off his front he doesn't strain after Kumpo: straight ahead
    inline constexpr float kLookPerSecond = 3.0f;   // radians a second his head turns
    inline constexpr float kNeckShare = 1.0f / 3.0f;     // of the look his neck takes, the head the rest

    // The look toward something a_dx, a_dy, a_dz units from his head (Skyrim space), his body facing a_heading, within
    // what a neck turns; straight ahead when it's behind him.
    inline Look LookToward(float a_dx, float a_dy, float a_dz, float a_heading)
    {
        constexpr float kPi = 3.14159265f;
        const float     flat = std::sqrt(a_dx * a_dx + a_dy * a_dy);
        if (flat < 1.0f) {
            return {};
        }
        const float yaw = std::remainder(std::atan2(a_dx, a_dy) - a_heading, 2.0f * kPi);
        if (std::abs(yaw) > kLookBehind) {
            return {};
        }
        return { std::clamp(yaw, -kLookYawMax, kLookYawMax), std::clamp(std::atan2(a_dz, flat), -kLookDownMax, kLookUpMax) };
    }

    // a_look a_delta seconds on toward a_target, each angle at kLookPerSecond.
    inline Look TurnLook(const Look& a_look, const Look& a_target, float a_delta)
    {
        const float step = kLookPerSecond * (std::max)(0.0f, a_delta);
        return { a_look.yaw + std::clamp(a_target.yaw - a_look.yaw, -step, step),
            a_look.pitch + std::clamp(a_target.pitch - a_look.pitch, -step, step) };
    }

    // The turn a_share of a_look makes, in his model's frame (+Y his front, +Z up), m[row][column] for column vectors
    // (as NiMatrix3): pitched up about his X first, then turned about his up.
    inline void LookMatrix(const Look& a_look, float a_share, float (&m)[3][3])
    {
        const float cy = std::cos(a_look.yaw * a_share), sy = std::sin(a_look.yaw * a_share);
        const float cp = std::cos(a_look.pitch * a_share), sp = std::sin(a_look.pitch * a_share);
        m[0][0] = cy;
        m[0][1] = sy * cp;
        m[0][2] = -sy * sp;
        m[1][0] = -sy;
        m[1][1] = cy * cp;
        m[1][2] = -cy * sp;
        m[2][0] = 0.0f;
        m[2][1] = sp;
        m[2][2] = cp;
    }

    // The rest of a_look his head turns about itself once his neck has turned a_neckShare of it (and the head with
    // it): all of it, less the neck's turn (whole * neck transposed), so the two together are the whole look once.
    inline void HeadTurn(const Look& a_look, float a_neckShare, float (&m)[3][3])
    {
        float whole[3][3], neck[3][3];
        LookMatrix(a_look, 1.0f, whole);
        LookMatrix(a_look, a_neckShare, neck);
        for (int r = 0; r < 3; r++) {
            for (int c = 0; c < 3; c++) {
                m[r][c] = 0.0f;
                for (int k = 0; k < 3; k++) {
                    m[r][c] += whole[r][k] * neck[c][k];
                }
            }
        }
    }

    // How far up (radians, down below 0) his face is turned from his head as baked: a_rest his head's turn in his
    // model's frame as baked (his front +Y), a_now as drawn. Seen from any heading. Measured from the bake, so it is
    // the look's pitch as drawn; that the baked head is level is MSC's (TeimoMoves.Straighten).
    inline float FrontPitch(const float (&a_rest)[3][3], const float (&a_now)[3][3])
    {
        // His face's way in the head's own frame is the rest turn's inverse (its transpose) on +Y: its second row.
        const float z = a_now[2][0] * a_rest[1][0] + a_now[2][1] * a_rest[1][1] + a_now[2][2] * a_rest[1][2];
        return std::asin(std::clamp(z, -1.0f, 1.0f));
    }
}
