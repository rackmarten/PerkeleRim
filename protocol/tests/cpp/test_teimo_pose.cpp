#include <doctest/doctest.h>

#include "../../cpp/teimo_pose.h"

#include <cmath>

using namespace PerkeleRim;
using Teimo::Look;

namespace
{
    Protocol::TeimoBone Bone(float a_x, float a_angleZ)  // at (a_x, 0, 0), turned a_angleZ about Z
    {
        Protocol::TeimoBone b{};
        b.translation[0] = a_x;
        b.rotation[2] = std::sin(a_angleZ / 2.0f);
        b.rotation[3] = std::cos(a_angleZ / 2.0f);
        return b;
    }

    float AngleZ(const Protocol::TeimoBone& a_b) { return 2.0f * std::atan2(a_b.rotation[2], a_b.rotation[3]); }

    Protocol::TeimoPose Pose(float a_x, float a_angleZ)
    {
        Protocol::TeimoPose p{};
        p.model = 1;
        p.count = 2;
        p.bones[0] = Bone(a_x, a_angleZ);
        p.bones[1] = Bone(-a_x, -a_angleZ);
        return p;
    }
}

TEST_CASE("a bone blends along the line and the shorter arc")
{
    const auto half = Teimo::Blend(Bone(0.0f, 0.0f), Bone(10.0f, 1.0f), 0.5f);
    CHECK(half.translation[0] == doctest::Approx(5.0f));
    CHECK(AngleZ(half) == doctest::Approx(0.5f));
    // -q is the same turn as q: blending to it stays put rather than going the long way round.
    auto flipped = Bone(0.0f, 0.2f);
    for (auto& r : flipped.rotation) {
        r = -r;
    }
    CHECK(std::abs(AngleZ(Teimo::Blend(Bone(0.0f, 0.2f), flipped, 0.5f))) == doctest::Approx(0.2f));
    CHECK(Teimo::Blend(Bone(0.0f, 0.0f), Bone(10.0f, 1.0f), 2.0f).translation[0] == doctest::Approx(10.0f));
}

TEST_CASE("poses at MSC's pace blend smoothly from where he is shown")
{
    Teimo::PoseBlend blend;
    CHECK_FALSE(blend.Any());
    blend.Arrive(Pose(0.0f, 0.0f), 1.0);
    CHECK(blend.Any());
    CHECK(blend.Count() == 2);
    CHECK(blend.At(0, 1.0).translation[0] == doctest::Approx(0.0f));  // the first pose shows as it is

    blend.Arrive(Pose(3.0f, 0.3f), 1.0 + 1.0 / 30.0);  // MSC's 30 Hz
    const double start = 1.0 + 1.0 / 30.0;
    CHECK(blend.At(0, start).translation[0] == doctest::Approx(0.0f));
    CHECK(blend.At(0, start + 1.0 / 60.0).translation[0] == doctest::Approx(1.5f));  // half way a frame later at 60 fps
    CHECK(blend.At(1, start + 1.0 / 60.0).translation[0] == doctest::Approx(-1.5f));
    CHECK(AngleZ(blend.At(0, start + 1.0 / 60.0)) == doctest::Approx(0.15f));
    CHECK(blend.Progress(start + 1.0 / 30.0) == doctest::Approx(1.0f));
    CHECK(blend.At(0, start + 1.0).translation[0] == doctest::Approx(3.0f));  // and there it stays

    // The next pose early: it starts from where he is shown then, so he never jumps.
    const double early = start + 1.0 / 60.0;
    blend.Arrive(Pose(6.0f, 0.0f), early);
    CHECK(blend.At(0, early).translation[0] == doctest::Approx(1.5f));
}

TEST_CASE("poses coming unevenly still blend at MSC's pace, not the last gap's")
{
    Teimo::PoseBlend blend;
    double           now = 0.0;
    blend.Arrive(Pose(0.0f, 0.0f), now);
    for (int i = 1; i <= 40; i++) {
        now += (i % 2) ? 0.004 : 0.062;  // two poses close together, then a long wait: 1/30 s apart on average
        blend.Arrive(Pose(static_cast<float>(i), 0.0f), now);
        if (i > 20) {
            // Right after a pose that came only 4 ms after the one before, the blend still lasts about a 30th of a second.
            const float progress = blend.Progress(now + 0.015);
            CHECK(progress > 0.3f);
            CHECK(progress < 0.7f);
        }
    }
}

TEST_CASE("after a pause a pose blends in quickly, and a new skeleton starts afresh")
{
    Teimo::PoseBlend blend;
    blend.Arrive(Pose(0.0f, 0.0f), 0.0);
    blend.Arrive(Pose(10.0f, 0.0f), 5.0);  // his stance kept after a quiet while
    CHECK(blend.Progress(5.0 + Teimo::kBlendLongest) == doctest::Approx(1.0f));
    CHECK(blend.At(0, 5.0 + Teimo::kBlendLongest / 2.0).translation[0] == doctest::Approx(5.0f));

    Protocol::TeimoPose three = Pose(7.0f, 0.0f);
    three.count = 3;
    blend.Arrive(three, 5.01);
    CHECK(blend.Count() == 3);
    CHECK(blend.At(0, 5.01).translation[0] == doctest::Approx(7.0f));
}

TEST_CASE("a clock set back (a save loaded) starts afresh and keeps MSC's pace")
{
    Teimo::PoseBlend blend;
    blend.Arrive(Pose(0.0f, 0.0f), 600.0);
    blend.Arrive(Pose(1.0f, 0.0f), 600.0 + 1.0 / 30.0);
    blend.Arrive(Pose(9.0f, 0.0f), 0.5);  // the clock back at 0
    CHECK(blend.At(0, 0.5).translation[0] == doctest::Approx(9.0f));
    blend.Arrive(Pose(12.0f, 0.0f), 0.5 + 1.0 / 30.0);
    // Still a 30th of a second per pose, not snapped through a pace gone negative.
    CHECK(blend.At(0, 0.5 + 1.0 / 30.0 + 1.0 / 60.0).translation[0] == doctest::Approx(10.5f).epsilon(0.05));
}

TEST_CASE("he looks at Kumpo within what a neck turns")
{
    constexpr float kPi = 3.14159265f;
    // Facing north, Kumpo straight ahead and level: no turn.
    auto look = Teimo::LookToward(0.0f, 100.0f, 0.0f, 0.0f);
    CHECK(look.yaw == doctest::Approx(0.0f));
    CHECK(look.pitch == doctest::Approx(0.0f));
    // Ahead and to his right (east), a little below.
    look = Teimo::LookToward(100.0f, 100.0f, -20.0f, 0.0f);
    CHECK(look.yaw == doctest::Approx(kPi / 4.0f));
    CHECK(look.pitch == doctest::Approx(std::atan2(-20.0f, std::sqrt(20000.0f))));
    // The same, him facing east: Kumpo is now to his left.
    CHECK(Teimo::LookToward(100.0f, 100.0f, 0.0f, kPi / 2.0f).yaw == doctest::Approx(-kPi / 4.0f));
    // Far to the side: as far as his neck goes. Right above him: as far up.
    CHECK(Teimo::LookToward(100.0f, -10.0f, 0.0f, 0.0f).yaw == doctest::Approx(Teimo::kLookYawMax));
    CHECK(Teimo::LookToward(0.0f, 10.0f, 500.0f, 0.0f).pitch == doctest::Approx(Teimo::kLookUpMax));
    // Behind him: straight ahead.
    look = Teimo::LookToward(-10.0f, -100.0f, 0.0f, 0.0f);
    CHECK(look.yaw == doctest::Approx(0.0f));
    CHECK(look.pitch == doctest::Approx(0.0f));
}

TEST_CASE("his head turns at its pace, and the turn points his front at the look")
{
    const auto turned = Teimo::TurnLook({}, { 1.0f, -0.2f }, 0.1f);
    CHECK(turned.yaw == doctest::Approx(Teimo::kLookPerSecond * 0.1f));
    CHECK(turned.pitch == doctest::Approx(-0.2f));

    float m[3][3];
    const Look look{ 0.5f, 0.3f };
    Teimo::LookMatrix(look, 1.0f, m);
    // His front (+Y) turned: clockwise by the yaw seen from above, up by the pitch.
    CHECK(m[0][1] == doctest::Approx(std::sin(0.5f) * std::cos(0.3f)));
    CHECK(m[1][1] == doctest::Approx(std::cos(0.5f) * std::cos(0.3f)));
    CHECK(m[2][1] == doctest::Approx(std::sin(0.3f)));
    // A rotation: columns of unit length, at right angles.
    for (int c = 0; c < 3; c++) {
        CHECK(m[0][c] * m[0][c] + m[1][c] * m[1][c] + m[2][c] * m[2][c] == doctest::Approx(1.0f));
    }
    CHECK(m[0][0] * m[0][1] + m[1][0] * m[1][1] + m[2][0] * m[2][1] == doctest::Approx(0.0f));
    // A share of it: none is no turn.
    Teimo::LookMatrix(look, 0.0f, m);
    CHECK(m[0][0] == doctest::Approx(1.0f));
    CHECK(m[1][1] == doctest::Approx(1.0f));
    CHECK(m[2][2] == doctest::Approx(1.0f));
}

namespace
{
    void Multiply(const float (&a)[3][3], const float (&b)[3][3], float (&out)[3][3])
    {
        for (int r = 0; r < 3; r++) {
            for (int c = 0; c < 3; c++) {
                out[r][c] = a[r][0] * b[0][c] + a[r][1] * b[1][c] + a[r][2] * b[2][c];
            }
        }
    }

    // A head bone's turn in his model's frame as baked, its own axes nowhere near his model's (as a rig's often are).
    void Baked(float (&m)[3][3])
    {
        float a[3][3], b[3][3];
        Teimo::LookMatrix({ 2.0f, 0.9f }, 1.0f, a);
        // Then rolled a quarter turn about his front (+Y): X to Z.
        const float roll[3][3] = { { 0.0f, 0.0f, -1.0f }, { 0.0f, 1.0f, 0.0f }, { 1.0f, 0.0f, 0.0f } };
        Multiply(roll, a, b);
        for (int r = 0; r < 3; r++) {
            for (int c = 0; c < 3; c++) {
                m[r][c] = b[r][c];
            }
        }
    }
}

TEST_CASE("his face points up and down by the look's pitch, whatever his head bone's axes")
{
    float rest[3][3], turn[3][3], now[3][3];
    Baked(rest);
    CHECK(Teimo::FrontPitch(rest, rest) == doctest::Approx(0.0f).epsilon(1e-4));
    for (const Look look : { Look{ 0.0f, -0.3f }, Look{ 0.8f, 0.2f }, Look{ -1.1f, -0.45f } }) {
        Teimo::LookMatrix(look, 1.0f, turn);
        Multiply(turn, rest, now);  // as Teimo.cpp turns his head node: turn * local
        CHECK(Teimo::FrontPitch(rest, now) == doctest::Approx(look.pitch).epsilon(1e-4));
    }
}

TEST_CASE("his neck and head together turn the look once: the pitch isn't taken twice")
{
    const Look look{ 0.7f, -0.25f };
    float      neck[3][3], head[3][3], both[3][3], whole[3][3];
    Teimo::LookMatrix(look, Teimo::kNeckShare, neck);
    Teimo::HeadTurn(look, Teimo::kNeckShare, head);
    Multiply(head, neck, both);  // the neck turns the head with it, then the head the rest
    Teimo::LookMatrix(look, 1.0f, whole);
    for (int r = 0; r < 3; r++) {
        for (int c = 0; c < 3; c++) {
            CHECK(both[r][c] == doctest::Approx(whole[r][c]).epsilon(1e-4));
        }
    }
    // Without a neck the head takes all of it.
    Teimo::HeadTurn(look, 0.0f, head);
    for (int r = 0; r < 3; r++) {
        for (int c = 0; c < 3; c++) {
            CHECK(head[r][c] == doctest::Approx(whole[r][c]).epsilon(1e-4));
        }
    }
    float rest[3][3], now[3][3];
    Baked(rest);
    Multiply(both, rest, now);
    CHECK(Teimo::FrontPitch(rest, now) == doctest::Approx(look.pitch).epsilon(1e-4));
}
