using TechnicalDogsbody.Optimizely.ContentSeeder.Providers.Ai;

namespace TechnicalDogsbody.Optimizely.ContentSeeder.AI;

/// <summary>
/// The explainer written at the top of each day's text transcript and into the folder's README.txt, so
/// someone who has never seen the seeder can read a transcript.
/// </summary>
internal static class ChatTranscriptGuide
{
    public const string ReadmeFileName = "README.txt";

    /// <summary>A short description of each kind of chat, shown in every chat's heading.</summary>
    public static string Describe(AiRequestKind kind) => kind switch
    {
        AiRequestKind.Translate => "Translate - an item translated from the master language",
        AiRequestKind.Shorten => "Shorten - texts rewritten to fit a word or character limit",
        _ => "Write - the first draft of an item, from the writing brief",
    };

    /// <summary>The header of a day's .txt file.</summary>
    public static string TextHeader(DateTimeOffset date) =>
        $"""
        CONTENT SEEDER - AI CHAT TRANSCRIPT FOR {date:yyyy-MM-dd}
        ################################################################################

        This file records every chat the Content Seeder had with its AI model on this day. A chat is
        one request sent to the model and the one reply it sent back. Chats are added as they finish,
        so when several run at once they can appear out of order. The same chats are in the .jsonl
        file of the same date, in a form for tools and scripts.

        {Body}

        ################################################################################
        THE CHATS FOLLOW
        ################################################################################


        """;

    /// <summary>The README.txt written into the transcripts folder.</summary>
    public static string Readme =>
        $"""
        CONTENT SEEDER - AI CHAT TRANSCRIPTS
        ################################################################################

        This folder records every chat the Content Seeder has with its AI model. A chat is one request
        sent to the model and the one reply it sent back. There is one pair of files per day:

          content-seeder-chats-yyyy-MM-dd.txt     for people to read
          content-seeder-chats-yyyy-MM-dd.jsonl   the same chats, for tools and scripts

        Chats are added as they finish, so when several run at once they can appear out of order.
        Transcripts hold the writing brief and the generated text. They never hold API keys.

        {Body}

        THE .jsonl FILE
        ---------------
        Each line is one complete JSON object for one chat, with these properties:

          timestamp         when the chat started, with the server's UTC offset
          kind              Write, Translate or Shorten
          provider, model   the AI provider and model that answered
          contentType       the content type being written
          language          its language tag, for example "en" or "sv"
          outcome           Completed, Declined, TokenLimit, Failed or Cancelled
          durationSeconds   how long the chat took
          finishReason      why the model stopped, as the service reported it (stop, length...)
          usage             inputTokens and outputTokens, when the service reports them
          messages          the system prompt, user prompt and reply, as role and content
          jsonSchema        the JSON object the reply had to match
          error             the error the service returned, or null
        """;

    private const string Body =
        """
        HOW TO READ A CHAT IN THE .txt FILE
        -----------------------------------
        Each chat starts with a heading between two lines of "=" characters:

          Started    when the chat started, with the server's UTC offset
          Kind       Write, Translate or Shorten (see KINDS OF CHAT)
          Item       the content type being written, and its language
          Model      the AI provider and the model that answered
          Outcome    how the chat ended (see OUTCOMES), and how long it took
          Tokens     tokens sent and received, when the service reports them

        Then up to four sections, each starting with a "---" line:

          SYSTEM PROMPT   the standing instructions sent to the model
          USER PROMPT     the request for this one item
          MODEL REPLY     the model's reply, exactly as it was received
          ERROR           only when the chat failed: the error the service returned

        The model is also sent a JSON schema: the exact JSON object its reply must match, with one
        text value per field. It is in the .jsonl file only.

        KINDS OF CHAT
        -------------
        Write
          The first draft of one content item: a page, block, section or Visual Builder element.
          All of an item's text fields are written in one chat, so they read as one piece.

          System prompt: fixed instructions (write realistic copy an editor would publish, never
          lorem ipsum), then the site-wide writing brief from the seed definition: about the site,
          tone of voice, audience, house style and words to avoid. Only the parts the brief sets
          appear. It is the same for every Write chat of one seed definition.

          User prompt: the content type and the language; any guidance the brief gives for that
          content type; an "angle" picked at random (a how-to, a customer story...) so items of the
          same type differ; then the fields to fill. Each field says whether it is short plain text
          or rich text, and which HTML tags rich text may use, followed by any guidance and word or
          character limit the brief sets for it. Last comes the reply format.

        Translate
          One content item translated from the master language into another language. Each extra
          language is translated from the saved master-language text, not written afresh.

          System prompt: translator instructions (keep the meaning, tone and formatting, and
          translate everything), with the writing brief for context.

          User prompt: the master-language text of each field, as JSON, to be sent back translated.

        Shorten
          Sent when a short text field broke its word or character limit. The model is asked once
          to rewrite those texts to fit. Anything still too long is then cut to fit.

          System prompt: editor instructions. User prompt: each text with its limit.

        Field names are the content type's property names. A field of a block inside the item is
        prefixed with the property that holds the block, as in "Hero_Heading", and an item of a list
        is numbered, as in "Cards_2_Title".

        OUTCOMES
        --------
          Completed    The model replied. The seeder then checks the reply: it keeps only valid
                       JSON, removes HTML that is not allowed and enforces limits, so the published
                       text can differ from the reply. A reply that is not valid JSON is discarded.
          Declined     The service's content filter refused, or the model declined.
          TokenLimit   The reply reached the output token limit (MaxOutputTokens) and was cut off.
          Failed       The service returned an error, shown under ERROR.
          Cancelled    The run was stopped while the chat was waiting.

        When a reply is not used, the item keeps generated placeholder text instead. An error that
        means every request will fail (a bad API key, an unknown model) stops AI writing for the rest
        of that run, so later items have no chats.
        """;
}
