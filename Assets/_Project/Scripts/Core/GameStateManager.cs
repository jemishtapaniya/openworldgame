using System;
using UnityEngine;

namespace BusGame.Core
{
    public enum GameState
    {
        Login,
        LocationSelect,
        Loading,
        Playing,
        Paused
    }

    /// <summary>
    /// Central game state machine controlling login, world spawning, driving, and pause states.
    /// </summary>
    public class GameStateManager : MonoBehaviour
    {
        public GameState CurrentState { get; private set; } = GameState.Login;

        public event Action<GameState, GameState> OnStateChanged;

        public void SetState(GameState nextState)
        {
            if (CurrentState == nextState) return;
            GameState prev = CurrentState;
            CurrentState = nextState;
            Time.timeScale = nextState == GameState.Paused ? 0f : 1f;
            AudioListener.pause = nextState == GameState.Paused;
            OnStateChanged?.Invoke(prev, nextState);
        }

        public void TogglePause()
        {
            if (CurrentState == GameState.Playing)
                SetState(GameState.Paused);
            else if (CurrentState == GameState.Paused)
                SetState(GameState.Playing);
        }
    }
}
