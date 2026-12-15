package com.metaspine.mobile;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.ClipDrawable;
import android.graphics.drawable.RippleDrawable;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import com.metaspine.unity.trackerbindings.R.drawable;
import static com.metaspine.mobile.NativePageMetrics.*;

/** The guide reserves three lines even when a step only needs two. */
final class CalibrationPage extends LinearLayout {
    private static final int BLUE = 0xff4583d3, LINK = 0xff2f65ae, INK = 0xff1b1b23, MUTED = 0xff454b54;
    private static final int WHITE = 0xffffffff;
    private static final float CARD_WIDTH = WIDTH - 2 * SIDE;
    private static final float GUIDE_TOP = 122, GUIDE_HEIGHT = 399.5f;
    private static final float VOICE_TOP = GUIDE_TOP + GUIDE_HEIGHT + 16;
    private static final float GUIDE_BODY = VOICE_TOP + 68 + 16;
    private final Panel body, footer;
    private final ScrollView scroll;
    private final OnClickListener onPrimary, onRetry, onReplay;
    private TextView message, seconds, voiceTitle;
    private Button replay, primary;
    private ImageView pauseIcon;
    private ClipDrawable remaining;
    private SupinePoseView diagram;
    private float guideTrim;

    @Override protected void onMeasure(int widthSpec, int heightSpec) {
        float scale = NativePageMetrics.scale(MeasureSpec.getSize(widthSpec) - getPaddingLeft() - getPaddingRight());
        int height = MeasureSpec.getSize(heightSpec) - getPaddingTop() - getPaddingBottom();
        int available = height - Math.round(HEADER * scale) - Math.round(FOOTER * scale);
        float trim = voiceTitle == null || scale <= 0 ? 0 :
            Math.min(100, Math.max(0, GUIDE_BODY - available / scale));
        if (guideTrim != trim) {
            guideTrim = trim;
            body.forceLayout();
        }
        super.onMeasure(widthSpec, heightSpec);
    }

    static final class Step {
        final String title, voice;
        final int illustration;
        final String[] tags, lines;

        Step(String title, String voice, int illustration, String[] tags, String... lines) {
            this.title = title;
            this.voice = voice;
            this.illustration = illustration;
            this.tags = tags;
            this.lines = lines;
        }
    }

    CalibrationPage(Context context, String mode, OnClickListener back, OnClickListener primaryAction,
                    OnClickListener retryAction, OnClickListener replayAction) {
        super(context);
        onPrimary = primaryAction;
        onRetry = retryAction;
        onReplay = replayAction;
        setOrientation(VERTICAL);
        setBackgroundResource(drawable.cal_page);
        Panel header = new Panel(HEADER);
        header.setBackgroundResource(drawable.cal_header);
        header.text(mode, 17, 0xff4a78b5, true, HEADER, 0, WIDTH - 2 * HEADER, HEADER, Gravity.CENTER);
        header.image(drawable.cal_back, 24, 21, 16, 14);
        Button arrow = header.button("", 0, 0, 0, 10, 6, 44, 44, back);
        arrow.setContentDescription("返回");
        addView(header, -1, -2);
        scroll = new ScrollView(context);
        scroll.setVerticalScrollBarEnabled(false);
        addView(scroll, new LayoutParams(-1, 0, 1));
        body = new Panel(0);
        scroll.addView(body, -1, -2);
        footer = new Panel(FOOTER);
        addView(footer, -1, -2);
    }

    private void reset(float contentHeight) {
        body.removeAllViews();
        body.height = contentHeight;
        footer.removeAllViews();
        footer.setAlpha(1);
        scroll.scrollTo(0, 0);
        message = seconds = voiceTitle = null;
        replay = primary = null;
        pauseIcon = null;
        remaining = null;
        diagram = null;
    }

    void showNotice(String error) {
        reset(250);
        boolean failed = error != null;
        body.label(failed ? "校准未完成" : "正在连接追踪器…", 26, BLUE, true, SIDE, 16, CARD_WIDTH, 44);
        body.image(drawable.cal_countdown_card, 20, 78, 350, 73);
        body.text(failed ? error : "五个传感器全部在线后，将自动播放动作提示。", 15, INK, false,
            36, 80, 318, 69, Gravity.LEFT | Gravity.CENTER_VERTICAL).setMaxLines(3);
        message = body.label(failed ? "请重新校准" : "正在检查连接", 15, failed ? 0xffad2727 : MUTED,
            true, 36, 166, 318, 40);
        Button action = footer.button(failed ? "重新校准" : "等待连接", 17, MUTED, drawable.cal_pause_button,
            SIDE, 0, CARD_WIDTH, BUTTON, onRetry);
        action.setEnabled(failed);
    }

    void showGuide(Step step, int index, int total) {
        float voiceTop = VOICE_TOP;
        reset(GUIDE_BODY);
        body.label("第 " + (index + 1) + " 步", 13, BLUE, true, 20, 16, 130, 26);
        body.text("共 " + total + " 步", 13, MUTED, false, 240, 16, 130, 26, Gravity.RIGHT | Gravity.CENTER_VERTICAL);
        float segment = (CARD_WIDTH - 6 * (total - 1)) / total;
        for (int i = 0; i < total; i++) {
            int track = total == 2 ? (i <= index ? drawable.cal_progress2_on : drawable.cal_progress2_off)
                : i == 0 ? drawable.cal_progress3_on : i <= index ? drawable.cal_progress3_mid : drawable.cal_progress3_off;
            body.image(track, 20 + i * (segment + 6), 47, segment, 6);
        }
        body.label(step.title, 26, BLUE, true, 20, 65, 350, 44);
        body.image(drawable.cal_guide_long, SIDE, GUIDE_TOP, CARD_WIDTH, GUIDE_HEIGHT);
        body.image(drawable.cal_panel, 36, 138, 318, 236);
        // The five original illustrations are exported at 2x, centred without cropping.
        ImageView pose = body.image(step.illustration, 45, 146, 300, 220);
        pose.setScaleType(ImageView.ScaleType.FIT_CENTER);
        pose.setContentDescription(step.title);
        float x = 36;
        for (String tag : step.tags) {
            float width = 20 + 13 * tag.length();
            int chip = tag.length() == 4 ? drawable.cal_tag4 : tag.length() == 5 ? drawable.cal_tag5 : drawable.cal_tag6;
            body.image(chip, x, 388, width, 27);
            body.text(tag, 13, LINK, true, x, 388, width, 27, Gravity.CENTER);
            x += width + 6;
        }
        for (int i = 0; i < step.lines.length; i++)
            body.label(step.lines[i], 15, INK, false, 36, 428.5f + i * 25.5f, 318, 25.5f);

        body.image(drawable.cal_voice_card, 20, voiceTop, 350, 68);
        body.image(drawable.cal_speaker_bg, 34, voiceTop + 14, 40, 40);
        body.image(index == 2 ? drawable.cal_speaker_alt : drawable.cal_speaker,
            45.6f, voiceTop + 27.33f, 16.9f, 13.34f);
        voiceTitle = body.label("跟随语音摆好姿势", 15, INK, true, 86, voiceTop + 10, 180, 26);
        message = body.label("", 13, MUTED, false, 86, voiceTop + 33, 182, 24);
        replay = body.button("重听语音", 14, LINK, drawable.cal_replay, 270, voiceTop + 12, 88, 44, onReplay);
        primary = footer.button("暂停校准", 17, MUTED, drawable.cal_pause_button, SIDE, 0, CARD_WIDTH, BUTTON, onPrimary);
        pauseIcon = footer.image(drawable.cal_pause, 152.5f, 20.75f, 9, 10.5f);
        guideControls(true, false);
    }

    void guideControls(boolean guiding, boolean paused) {
        primary.setEnabled(guiding || paused);
        primary.setText(guiding ? "暂停校准" : paused ? "继续校准" : "自动采集中");
        primary.setAlpha(primary.isEnabled() ? 1f : .55f);
        pauseIcon.setVisibility(guiding ? VISIBLE : GONE);
        footer.requestLayout();
        replay.setVisibility(guiding ? VISIBLE : GONE);
        voiceTitle.setText(guiding ? "跟随语音摆好姿势" : paused ? "校准已暂停" : "姿势采集");
    }

    void showPreview(String mode, String action, boolean automatic) {
        reset(565);
        body.label("校准完成", 26, BLUE, true, SIDE, 16, CARD_WIDTH, 44);
        body.label(mode + "方向已记录，可以开始训练", 14, MUTED, false, SIDE, 55, CARD_WIDTH, 28);
        body.image(drawable.cal_result_card, 20, 95, 350, 360);
        TextView title = body.label("校准后的骨架", 16, INK, true, 36, 107, 220, 32);
        body.image(drawable.cal_success, 286, 112.5f, 68, 21);
        body.text("方向正常", 12, 0xff0b7268, true, 286, 112.5f, 68, 21, Gravity.CENTER);
        body.image(drawable.cal_panel, 36, 147, 318, 236);
        diagram = new SupinePoseView(getContext());
        body.place(diagram, 46, 182, 298, 184, 0);
        body.image(drawable.cal_front, 48, 157, 40, 21);
        TextView front = body.text("正面", 12, MUTED, true, 48, 157, 40, 21, Gravity.CENTER);
        body.image(drawable.cal_left, 256, 162.5f, 10, 10);
        body.label("左侧", 12, MUTED, true, 270, 157, 30, 21);
        body.image(drawable.cal_right, 304, 162.5f, 10, 10);
        body.label("右侧", 12, MUTED, true, 318, 157, 30, 21);
        Button toggle = body.button("查看五点方向", 15, LINK, drawable.cal_toggle, 36, 395, 318, 44, v -> {
            diagram.switchView();
            boolean full = diagram.showsFullSkeleton();
            title.setText(full ? "校准后的骨架" : "五点方向");
            front.setText(full ? "正面" : "斜视");
            ((Button) v).setText(full ? "查看五点方向" : "查看完整骨架");
        });
        body.image(drawable.cal_chevron, 240.33f, 412.33f, 5.34f, 9.34f);
        body.image(drawable.cal_countdown_card, 20, 471, 350, 73);
        if (automatic) {
            message = body.label("即将" + action, 15, INK, true, 36, 485, 260, 32);
            seconds = body.text("", 20, BLUE, true, 282, 482, 55, 34, Gravity.RIGHT | Gravity.CENTER_VERTICAL);
            body.label("秒", 14, MUTED, false, 340, 486, 20, 32);
            body.image(drawable.cal_countdown_track, 36, 524, 318, 6);
            remaining = new ClipDrawable(getContext().getDrawable(drawable.cal_countdown_fill),
                Gravity.LEFT, ClipDrawable.HORIZONTAL);
            ImageView bar = body.image(0, 36, 524, 318, 6);
            bar.setImageDrawable(remaining);
        } else {
            message = body.label("", 14, INK, true, 36, 485, 223, 44);
            replay = body.button("重听语音", 14, LINK, drawable.cal_replay, 270, 485, 88, 44, onReplay);
        }
        footer.button("重新校准", 17, LINK, drawable.cal_retry, SIDE, 0, 175, BUTTON, onRetry);
        primary = footer.button(automatic ? "立即" + action : "确认完成", 17, WHITE, drawable.cal_confirm,
            207, 0, 163, BUTTON, onPrimary);
        ((Slot) toggle.getLayoutParams()).endPadding = 22;
        diagram.readSkeleton();
    }

    void checking(boolean busy) {
        footer.setAlpha(busy ? .55f : 1);
        for (int i = 0; i < footer.getChildCount(); i++) footer.getChildAt(i).setEnabled(!busy);
        if (replay != null) replay.setEnabled(!busy);
    }

    void refreshSkeleton() { if (diagram != null) diagram.readSkeleton(); }
    void hint(String text) { message.setText(text); }
    void countdown(int value, int total) {
        seconds.setText(Integer.toString(value));
        remaining.setLevel(10000 * value / total);
    }

    /** Each panel scales to the safe width. Only the middle panel scrolls on short screens. */
    private final class Panel extends FrameLayout {
        float height;
        Panel(float height) { super(CalibrationPage.this.getContext()); this.height = height; }

        void place(View view, float x, float y, float w, float h, float font) {
            addView(view, new Slot(x, y, w, h, font));
        }

        ImageView image(int resource, float x, float y, float w, float h) {
            ImageView image = new ImageView(getContext());
            image.setScaleType(ImageView.ScaleType.FIT_XY);
            if (resource != 0) image.setImageResource(resource);
            place(image, x, y, w, h, 0);
            return image;
        }

        TextView label(String text, int size, int color, boolean bold, float x, float y, float w, float h) {
            return text(text, size, color, bold, x, y, w, h, Gravity.LEFT | Gravity.CENTER_VERTICAL);
        }

        TextView text(String text, int size, int color, boolean bold, float x, float y, float w, float h, int gravity) {
            TextView label = new TextView(getContext());
            label.setText(text);
            label.setTextColor(color);
            label.setGravity(gravity);
            label.setIncludeFontPadding(false);
            label.setMaxLines(1);
            if (bold) label.setTypeface(Typeface.DEFAULT_BOLD);
            place(label, x, y, w, h, size);
            return label;
        }

        Button button(String text, int size, int color, int art, float x, float y, float w, float h, OnClickListener click) {
            Button button = new Button(getContext());
            button.setText(text);
            button.setTextColor(color);
            button.setTypeface(Typeface.DEFAULT_BOLD);
            button.setIncludeFontPadding(false);
            button.setAllCaps(false);
            button.setLetterSpacing(0);
            button.setGravity(Gravity.CENTER);
            button.setStateListAnimator(null);
            button.setElevation(0);
            button.setBackground(new RippleDrawable(ColorStateList.valueOf(0x303688dd),
                art == 0 ? null : getContext().getDrawable(art), null));
            button.setPadding(0, 0, 0, 0);
            button.setOnClickListener(click);
            place(button, x, y, w, h, size);
            return button;
        }

        @Override protected void onMeasure(int widthSpec, int heightSpec) {
            float scale = NativePageMetrics.scale(MeasureSpec.getSize(widthSpec));
            float trim = this == body ? guideTrim : 0;
            for (int i = 0; i < getChildCount(); i++) {
                View child = getChildAt(i);
                Slot s = (Slot) child.getLayoutParams();
                s.leftMargin = Math.round(s.x * scale);
                // The guide card, illustration panel and centred artwork span the same flexible region.
                float y = s.y >= 388 ? s.y - trim : s.y;
                float h = s.y < 388 && s.y + s.h >= 366 ? s.h - trim : s.h;
                s.topMargin = Math.round(y * scale);
                s.width = Math.round((s.x + s.w) * scale) - s.leftMargin;
                s.height = Math.round((y + h) * scale) - s.topMargin;
                if (s.font > 0) ((TextView) child).setTextSize(TypedValue.COMPLEX_UNIT_PX, s.font * scale);
                if (child == primary && pauseIcon != null)
                    child.setPadding(pauseIcon.getVisibility() == VISIBLE ? Math.round(26 * scale) : 0, 0, 0, 0);
                if (s.endPadding != 0) child.setPadding(0, 0, Math.round(s.endPadding * scale), 0);
            }
            super.onMeasure(widthSpec, MeasureSpec.makeMeasureSpec(Math.round((height - trim) * scale), MeasureSpec.EXACTLY));
        }
    }

    private static final class Slot extends FrameLayout.LayoutParams {
        final float x, y, w, h, font;
        int endPadding;
        Slot(float x, float y, float w, float h, float font) {
            super(0, 0, Gravity.TOP | Gravity.LEFT);
            this.x = x; this.y = y; this.w = w; this.h = h; this.font = font;
        }
    }
}
