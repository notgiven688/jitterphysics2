# LLM Scene Builder

> Build a helicopter with rotating blades.

> Let the helicopter fall from the sky.

![JitterDemo generates a helicopter with spinning rotors, then drops it onto its skids after the second prompt.](../../media/screenshots/llm-scene-builder.gif)

The first prompt gives the helicopter two motorized hinges, one for each rotor. The second lifts the whole assembly ten meters and makes the airframe dynamic. Jitter simulates the fall, the bounce and the landing.

The GIF replays the saved scenes with the prompts typed in and the waits shortened.

## Try your own prompts

[Run JitterDemo](../../README.md#running-the-demos), select **LLM Scene Builder** and press **I** if the inspector is hidden.

Choose **OpenAI** and paste your API key, or choose **Local**, select **Ollama** or **LM Studio** and enter the model ID. OpenAI API charges may apply. The demo keeps the key in memory for the session.

Enter the first prompt and click **Generate**. The model describes the bodies, shapes and joints in JSON. JitterDemo validates the JSON and builds the scene.

Let the rotors spin for a few seconds. Replace the prompt with the second one and click **Refine**. The model receives your new prompt, the initial scene and a report of what happened during the simulation. Use **Copy report** to inspect that feedback.

The revised scene starts from its new initial state. **Undo** brings back the previous scene.
